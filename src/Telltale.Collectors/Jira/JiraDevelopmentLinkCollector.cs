using System.Globalization;
using System.Text.Json;
using Telltale.Collectors.Http;
using Telltale.Core;
using Telltale.Core.Configuration;
using Telltale.Core.Evidence;
using Telltale.Core.Intervals;
using Telltale.Core.Secrets;
using Telltale.Core.Storage;

namespace Telltale.Collectors.Jira;

/// <summary>
/// A read of Jira's development links that failed, with what it had read by then: the issues it came to,
/// each with what was read of it or as one of which that could not be read, so that the next read asks about
/// the others first. The read of the pull request links failed, or the read of the commits, or both: each
/// stopped part-way, or came to its end with Jira having given none of the issues it was asked about.
/// <see cref="Read"/> records what failed as <see cref="LinkReadStates.Failed"/>, or as
/// <see cref="LinkReadStates.Kept"/> where the issue had not changed in Jira since what the store held of it was
/// read (owner decisions D154 and D156), and the message says what was kept.
/// </summary>
public sealed class DevelopmentLinksReadStoppedException : UserFacingException
{
    public DevelopmentLinksReadStoppedException(string message, DevelopmentLinkBatch read, Exception? innerException = null)
        : base(message, innerException)
    {
        if (read.Source.State != LinkReadStates.Failed && read.Source.Commits != LinkReadStates.Failed)
        {
            throw new ArgumentException("What a failed read gives to be stored must record the pull request links or the commits as failed.", nameof(read));
        }

        Read = read;
    }

    /// <summary>What to store: the issues read by then, their links and commits, and what failed recorded as failed.</summary>
    public DevelopmentLinkBatch Read { get; }
}

/// <summary>
/// Reads the pull requests and the commits Jira lists among each stored issue's development links
/// (GLOSSARY: Issue; owner decisions D119, D121 and D142; the spec's "Shared SHA"), read-only. The two are
/// read and stored independently: what goes wrong with one costs an issue that one alone. Jira has no
/// supported API for them: they come from the endpoint
/// behind the issue's Development panel (<c>rest/dev-status</c>), which Atlassian treats as internal and may
/// change without notice. The owner accepted that. So this is a step of its own, run only while the
/// first-commit evidence is on and after Jira's own data is stored, and everything that goes wrong here is a
/// source that was not read, never an issue without links.
/// <para>
/// Of an answer only three things are read: which connected tools list pull requests or commits for the
/// issue, the address of each pull request, and the SHA of each commit. What is kept is less still: the
/// issue's ID with the store's identity of each pull request of a configured repository
/// (<see cref="PullRequestAddresses"/>), for a pull request of any other repository only that there is one,
/// and the issue's ID with each commit's SHA. The title, the branch names, the status and the names of the
/// author and the reviewers that Jira sends with a pull request never leave this class, and the address is
/// not kept; nor do the repository a commit is listed in, its address, its author, its author time as Jira
/// gives it, its message or the files it changed. A linked branch is not asked for. A linked commit is no
/// link to a pull request: it is kept to be looked for in the commit histories of the pull requests, and
/// what holds it is a candidate (GLOSSARY: Issue).
/// </para>
/// </summary>
public sealed class JiraDevelopmentLinkCollector
{
    // How many issues one after another may fail to give their links before the read is stopped as failed:
    // the third such failure in a row stops it. A few issues in a row is the endpoint failing, not an issue.
    private const int MaxUnreadIssuesInARow = 3;

    // The kind of development data that is a pull request, in the summary and as the detail's dataType.
    private const string PullRequests = "pullrequest";

    // The kind under which Jira lists the commits that name an issue, each in the repository it is in.
    private const string Repositories = "repository";

    private readonly JiraConnection _jira;
    private readonly TextWriter _notices;
    private readonly PullRequestAddresses _addresses;

    /// <param name="jira">
    /// The client the command read Jira's own data through: one client for the site in a command, so that a
    /// failure here is judged by what Jira answered before it in the command (owner decision D111) and is
    /// counted in the same time spent on Jira's failures (see <see cref="HostClient"/>).
    /// </param>
    /// <param name="notices">Where each issue whose links could not be read is announced: standard error. The client announces its own waits.</param>
    /// <param name="addresses">Tells which pull request of a configured repository an address names.</param>
    public JiraDevelopmentLinkCollector(JiraConnection jira, TextWriter notices, PullRequestAddresses addresses)
    {
        _jira = jira;
        _notices = notices;
        _addresses = addresses;
    }

    /// <summary>
    /// One of the two kinds of thing read of an issue, pull requests or commits, through one read: which
    /// issues it is still to be asked for, how many it was read of, and whether it stopped. Each kind is
    /// counted and judged by itself (owner decisions D142 and D145), by the rules one read of the links had before.
    /// </summary>
    private sealed class Kind(string name, Func<RawIssue, bool> isCurrent, Func<RawIssue, bool> failedBefore)
    {
        private int _newFailuresInARow;

        /// <summary>What a message calls the kind when it speaks of it alone.</summary>
        public string Name => name;

        /// <summary>How many issues the read was to ask about this kind: those the store does not hold it of as they are now, and those of the active sprint.</summary>
        public int ToRead { get; set; }

        /// <summary>
        /// Of how many issues the kind was read and is stored in this read: those Jira gave it of, and those
        /// whose summary lists nothing of it.
        /// </summary>
        public int Read { get; private set; }

        /// <summary>
        /// Of how many issues the kind was dealt with in this read, read or failed: all of those to read, unless
        /// the read stopped first.
        /// </summary>
        public int Handled { get; private set; }

        /// <summary>
        /// Of how many issues the kind had to be asked for, and of how many of those Jira gave it: an issue
        /// whose summary failed, or lists something of the kind, is asked for it; one whose summary lists
        /// nothing of it is neither asked nor answered for it (owner decision D153). D140's bound counts these.
        /// </summary>
        public int Asked { get; private set; }

        public int Answered { get; private set; }

        /// <summary>What the third failure in a row said, once there was one: the kind is not asked for again in this read.</summary>
        public string? StoppedBy { get; private set; }

        /// <summary>Jira's internal ID of the issue that third failure was of (owner decision D161).</summary>
        public string? StoppedAt { get; private set; }

        /// <summary>
        /// Whether this read kept what the store held of the kind for some issue whose read of it failed (owner
        /// decisions D154 and D156): such an issue is not stored without it.
        /// </summary>
        public bool KeptAny { get; private set; }

        public bool FailedBefore(RawIssue issue) => failedBefore(issue);

        /// <summary>Records that what the store held of the kind for an issue whose read of it failed was kept.</summary>
        public void Kept() => KeptAny = true;

        public bool IsCurrentFor(RawIssue issue) => isCurrent(issue);

        /// <summary>Whether the kind is to be asked for of this issue now: the store does not hold it as the issue is, or the issue is of the active sprint, and the kind has not stopped.</summary>
        public bool Wanted(RawIssue issue) => StoppedBy is null && !isCurrent(issue);

        /// <summary>Records that Jira gave the kind of the issue when it was asked for it.</summary>
        public void Given() => (Asked, Answered, Read, Handled, _newFailuresInARow) = (Asked + 1, Answered + 1, Read + 1, Handled + 1, 0);

        /// <summary>
        /// Records that the issue's summary lists nothing of the kind: it is read, as an issue without it, and
        /// was neither asked nor answered for it (owner decision D153). Jira answered for the issue, which ends
        /// a run of failures as before.
        /// </summary>
        public void NothingListed() => (Read, Handled, _newFailuresInARow) = (Read + 1, Handled + 1, 0);

        /// <summary>
        /// Records that the kind could not be read of the issue. A failure of an issue whose last read of the
        /// kind failed too, whether the store then kept what it held of it or not, says nothing new and is not
        /// counted; the third counted one in a row is the endpoint failing for this kind, and stops the kind
        /// and no other (owner decision D145). Returns whether it did.
        /// </summary>
        public bool Failed(RawIssue issue, string said)
        {
            (Asked, Handled) = (Asked + 1, Handled + 1);
            if (!failedBefore(issue) && ++_newFailuresInARow >= MaxUnreadIssuesInARow)
            {
                (StoppedBy, StoppedAt) = (said, issue.IssueId);
            }

            return StoppedBy is not null;
        }
    }

    /// <summary>
    /// Asks Jira about every issue in <paramref name="stored"/> of which the store does not hold its pull
    /// request links or its commits as they are now: an issue never asked about, one of which either could
    /// not be read, one that changed since they were read, and every issue after a backfill
    /// (<see cref="RawIssueLinkRead.IsCurrentFor"/>, <see cref="RawIssueCommitRead.IsCurrentFor"/>); and
    /// about every issue of the active sprint, for both, whatever the store holds of it (owner decision
    /// D159). An issue of no active sprint is asked only for what the store lacks of it. Under another scope
    /// than the stored links were matched against, that is everything of every issue, and the batch replaces
    /// what the store holds.
    /// </summary>
    /// <remarks>
    /// The pull request links and the commits are two reads that share the issue's summary request (owner
    /// decision D142). Each has its own state for an issue, keeps what it read whatever became of the other,
    /// and is judged by the same rules, each for itself:
    /// <list type="bullet">
    /// <item>One issue of which a kind is refused (403, 404) or given in a shape the tool does not know keeps
    /// what the store held of the kind while the issue has not changed in Jira since it was read
    /// (<see cref="LinkReadStates.Kept"/>, owner decision D156), and is stored without it otherwise
    /// (<see cref="LinkReadStates.Failed"/>). Either way it is asked about it again at every read, and does
    /// not stop the others from being read.</item>
    /// <item>The third such issue in a row stops the asking for that kind in this read; one whose last read
    /// of the kind failed too, kept or not, is not counted among them, since its failing again says nothing
    /// new. The other kind goes on to the last issue. When both have stopped, the read stops.</item>
    /// <item>A kind that three or more issues were asked for and that Jira gave of none has failed,
    /// though the read came to its end: an endpoint that refuses everything of one kind is not a read of it
    /// that succeeded, however often it is asked (owner decisions D121, D140 and D145: counted for each kind). One
    /// or two issues are those issues' failure, not the source's. An issue whose summary lists nothing of
    /// the kind is neither asked nor answered for it (owner decision D153), so other issues Jira answered do
    /// not make such a read one that ended.</item>
    /// </list>
    /// A client that gave up (<see cref="HostGaveUpException"/>) is never about one issue or one kind and
    /// stops the read at once; what was read of that issue before it is kept, and of what was not, what the
    /// store held is kept while the issue has not changed since it was read (<see cref="LinkReadStates.Kept"/>,
    /// owner decision D154) and is removed otherwise, the issue stored as failed. The issues of which
    /// something failed before, or at which a read gave up, are asked about after all the others, the one
    /// asked longest ago first (<see cref="RawIssueLinkRead.Attempt"/>): an issue that stops every read is
    /// then the last of them and cannot keep another from getting its turn.
    /// <para>
    /// A read in which either kind failed throws a <see cref="DevelopmentLinksReadStoppedException"/>, which
    /// carries everything that was read, of both kinds, to be stored.
    /// </para>
    /// </remarks>
    public async Task<DevelopmentLinkBatch> FetchAsync(RawData stored, CancellationToken cancellationToken)
    {
        var scope = _addresses.Scope;
        var replaces = stored.DevelopmentLinkSource is { } source && source.Scope != scope;
        var knownLinks = replaces ? [] : stored.IssueLinkReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        var knownCommits = replaces ? [] : stored.IssueCommitReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);

        // Every issue of the active sprint is asked about at every sync, whatever the store holds of it (owner
        // decision D159): Jira does not move an issue's update time when a pull request or a commit is linked
        // to it. The active sprint is the board's sprint whose state is active as this command read the
        // board's sprints: Jira's batch, stored before this step, wrote the state of every sprint the board
        // lists. An issue is in it when its Sprint field lists it; one stored before that field was fetched is
        // in no sprint that is known.
        var activeSprintIds = stored.Sprints.Where(sprint => sprint.State == SprintStates.Active).Select(sprint => sprint.SprintId).ToHashSet(StringComparer.Ordinal);
        bool InTheActiveSprint(RawIssue issue) => activeSprintIds.Count > 0 && SprintMembership.ParseSprintIds(issue.SprintIds).Overlaps(activeSprintIds);
        var pullRequests = new Kind(
            "linked pull requests",
            issue => !InTheActiveSprint(issue) && knownLinks.TryGetValue(issue.IssueId, out var read) && read.IsCurrentFor(issue),
            issue => LastReadFailed(knownLinks.GetValueOrDefault(issue.IssueId)?.State));
        var commits = new Kind(
            "linked commits",
            issue => !InTheActiveSprint(issue) && knownCommits.TryGetValue(issue.IssueId, out var read) && read.IsCurrentFor(issue),
            issue => LastReadFailed(knownCommits.GetValueOrDefault(issue.IssueId)?.State));
        // An issue whose last read failed of either kind, with or without what the store held kept (owner decisions D154 and D156).
        bool FailedBefore(RawIssue issue) => pullRequests.FailedBefore(issue) || commits.FailedBefore(issue);
        long LastAskedAt(RawIssue issue) => Math.Max(knownLinks.GetValueOrDefault(issue.IssueId)?.Attempt ?? 0, knownCommits.GetValueOrDefault(issue.IssueId)?.Attempt ?? 0);
        var notCurrent = stored.Issues.Where(issue => !pullRequests.IsCurrentFor(issue) || !commits.IsCurrentFor(issue)).ToList();
        (pullRequests.ToRead, commits.ToRead) = (notCurrent.Count(issue => !pullRequests.IsCurrentFor(issue)), notCurrent.Count(issue => !commits.IsCurrentFor(issue)));

        // Those of which something failed at their last read, or at which the last read gave up, come after
        // all the others: one of them may stop this read as it stopped the last. Among them the one asked about longest ago comes first, by the
        // place each read has among all reads (RawIssueLinkRead.Attempt): the issue a read stopped at was
        // the last one asked about, so it is the last of them at the next read, and every other failed
        // issue gets its turn before it. In the store's own order an issue that stops every read would
        // keep those after it from ever being asked about again. An issue has one place for both kinds: it
        // is the issue that is asked, with one summary request, whatever is wanted of it.
        List<RawIssue> toAsk = [.. notCurrent.Where(issue => !FailedBefore(issue)), .. notCurrent.Where(FailedBefore).OrderBy(LastAskedAt)];

        // The place of the next read among all reads: one more than the highest the store holds, whatever scope it was read under.
        var attempt = stored.IssueLinkReads.Select(read => read.Attempt).Concat(stored.IssueCommitReads.Select(read => read.Attempt)).DefaultIfEmpty(0).Max();

        var reads = new List<RawIssueLinkRead>();
        var links = new List<RawPullRequestLink>();
        var commitReads = new List<RawIssueCommitRead>();
        var commitLinks = new List<RawCommitLink>();
        var storedWithout = new List<string>();
        HostGaveUpException? gaveUp = null;
        StoppedAt? stoppedAt = null;

        var jira = _jira.Client;
        foreach (var issue in toAsk)
        {
            var (wantLinks, wantCommits) = (pullRequests.Wanted(issue), commits.Wanted(issue));
            if (!wantLinks && !wantCommits)
            {
                continue;
            }

            var place = ++attempt;
            RawIssueLinkRead LinksRead(string state, bool outsideScope = false) => new(issue.IssueId, state, issue.Updated, outsideScope) { Attempt = place };
            RawIssueCommitRead CommitsRead(string state) => new(issue.IssueId, state, issue.Updated) { Attempt = place };

            // Of a kind that was wanted of the issue and could not be read, what the store held is kept while
            // the issue has not changed in Jira since it was read: it is still as of the issue's last change
            // (owner decisions D137, D154 and D156), so it is written again as it was, marked kept. Otherwise
            // the issue is stored without it, as failed (the reasoning of D132). Each kind for itself (D142).
            HeldOutcome KeepOrRemoveLinks()
            {
                var held = knownLinks.GetValueOrDefault(issue.IssueId);
                var listedAny = held is { PullRequestOutsideScope: true } || stored.PullRequestLinks.Any(link => link.IssueId == issue.IssueId);
                if (held is not null && held.UnchangedSinceRead(issue))
                {
                    reads.Add(held with { State = LinkReadStates.Kept, Attempt = place });
                    links.AddRange(stored.PullRequestLinks.Where(link => link.IssueId == issue.IssueId));
                    pullRequests.Kept();
                    return listedAny ? HeldOutcome.Kept : HeldOutcome.KeptNoneListed;
                }

                reads.Add(LinksRead(LinkReadStates.Failed));
                return Removed(held?.State, held?.IssueUpdated, listedAny);
            }

            HeldOutcome KeepOrRemoveCommits()
            {
                var held = knownCommits.GetValueOrDefault(issue.IssueId);
                var listedAny = stored.CommitLinks.Any(link => link.IssueId == issue.IssueId);
                if (held is not null && held.UnchangedSinceRead(issue))
                {
                    commitReads.Add(held with { State = LinkReadStates.Kept, Attempt = place });
                    commitLinks.AddRange(stored.CommitLinks.Where(link => link.IssueId == issue.IssueId));
                    commits.Kept();
                    return listedAny ? HeldOutcome.Kept : HeldOutcome.KeptNoneListed;
                }

                commitReads.Add(CommitsRead(LinkReadStates.Failed));
                return Removed(held?.State, held?.IssueUpdated, listedAny);
            }

            // What each kind's read of this issue came to: what its failure said, or that it was read.
            var (linksFailure, commitsFailure) = ((string?)null, (string?)null);
            var (linksDone, commitsDone) = (false, false);
            try
            {
                // The summary says which connected tools have something of each kind. It is one request for
                // both, so a refusal of it is the failure of everything asked of the issue; an answer that
                // is not understood for one kind is that kind's failure alone.
                var (toolsWithPullRequests, toolsWithCommits) = ((IReadOnlyList<string>?)null, (IReadOnlyList<string>?)null);
                try
                {
                    using var summary = await jira.GetAsync($"rest/dev-status/latest/issue/summary?issueId={issue.IssueId}", cancellationToken);
                    if (wantLinks)
                    {
                        try
                        {
                            toolsWithPullRequests = Read("development summary", () => ToolsWith(summary.RootElement, PullRequests));
                        }
                        catch (UserFacingException exception)
                        {
                            linksFailure = exception.Message;
                        }
                    }

                    if (wantCommits)
                    {
                        try
                        {
                            toolsWithCommits = Read("development summary", () => ToolsWith(summary.RootElement, Repositories));
                        }
                        catch (UserFacingException exception)
                        {
                            commitsFailure = exception.Message;
                        }
                    }
                }
                catch (UserFacingException exception) when (exception is not HostGaveUpException)
                {
                    (linksFailure, commitsFailure) = (wantLinks ? exception.Message : null, wantCommits ? exception.Message : null);
                }

                if (toolsWithPullRequests is not null)
                {
                    try
                    {
                        var (itsLinks, outsideScope) = await PullRequestLinksOfAsync(jira, issue.IssueId, toolsWithPullRequests, cancellationToken);
                        links.AddRange(itsLinks);
                        reads.Add(LinksRead(LinkReadStates.Read, outsideScope));
                        if (toolsWithPullRequests.Count > 0)
                        {
                            pullRequests.Given();
                        }
                        else
                        {
                            pullRequests.NothingListed();
                        }

                        linksDone = true;
                    }
                    catch (UserFacingException exception) when (exception is not HostGaveUpException)
                    {
                        linksFailure = exception.Message;
                    }
                }

                if (toolsWithCommits is not null)
                {
                    try
                    {
                        commitLinks.AddRange(await CommitsOfAsync(jira, issue.IssueId, toolsWithCommits, cancellationToken));
                        commitReads.Add(CommitsRead(LinkReadStates.Read));
                        if (toolsWithCommits.Count > 0)
                        {
                            commits.Given();
                        }
                        else
                        {
                            commits.NothingListed();
                        }

                        commitsDone = true;
                    }
                    catch (UserFacingException exception) when (exception is not HostGaveUpException)
                    {
                        commitsFailure = exception.Message;
                    }
                }
            }
            catch (HostGaveUpException exception)
            {
                // The client gave up: that is never one issue's failure, and the read stops here. What was
                // read of the issue before it is kept, and of what was wanted and not read, what the store
                // held is kept or removed as for a refusal. Either way the next read comes to this issue last.
                var linksAtStop = wantLinks && !linksDone ? KeepOrRemoveLinks() : HeldOutcome.NotWanted;
                var commitsAtStop = wantCommits && !commitsDone ? KeepOrRemoveCommits() : HeldOutcome.NotWanted;
                (gaveUp, stoppedAt) = (exception, new StoppedAt(issue.IssueId, linksAtStop, commitsAtStop));
                break;
            }

            // Of what could not be read of the issue, what the store held is kept or removed, and that is
            // said: of both kinds in one line when one failure took both, and of each for itself otherwise.
            // Of a kind that stops here and of which the store held nothing, nothing is said yet: the read's
            // own message says what stopped it. But where one failure took both and the store held something
            // of either, the issue's line says what became of each kind.
            var (linksAtFailure, commitsAtFailure) = (HeldOutcome.NotWanted, HeldOutcome.NotWanted);
            var (linksSaid, commitsSaid) = (false, false);
            if (linksFailure is not null)
            {
                linksAtFailure = KeepOrRemoveLinks();
                linksSaid = !pullRequests.Failed(issue, linksFailure) || linksAtFailure != HeldOutcome.NoneHeld;
            }

            if (commitsFailure is not null)
            {
                commitsAtFailure = KeepOrRemoveCommits();
                commitsSaid = !commits.Failed(issue, commitsFailure) || commitsAtFailure != HeldOutcome.NoneHeld;
            }

            if (linksFailure is not null && linksFailure == commitsFailure
                && ((linksSaid && commitsSaid) || linksAtFailure != HeldOutcome.NoneHeld || commitsAtFailure != HeldOutcome.NoneHeld))
            {
                storedWithout.Add(linksAtFailure == HeldOutcome.NoneHeld && commitsAtFailure == HeldOutcome.NoneHeld
                    ? $"Jira: the development links of issue {issue.IssueId} could not be read ({linksFailure}). "
                        + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync."
                    : $"Jira: the development links of issue {issue.IssueId} could not be read ({linksFailure}): "
                        + $"{WhatBecameOf(linksAtFailure, commitsAtFailure)}. It is asked about again at the next sync.");
            }
            else
            {
                if (linksSaid)
                {
                    storedWithout.Add(linksAtFailure == HeldOutcome.NoneHeld
                        ? $"Jira: the pull requests among the development links of issue {issue.IssueId} could not be read ({linksFailure}). "
                            + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync."
                        : $"Jira: the pull requests among the development links of issue {issue.IssueId} could not be read ({linksFailure}): "
                            + $"{WhatBecameOf(linksAtFailure, HeldOutcome.NotWanted)}. It is asked about again at the next sync.");
                }

                if (commitsSaid)
                {
                    storedWithout.Add(commitsAtFailure == HeldOutcome.NoneHeld
                        ? $"Jira: the commits among the development links of issue {issue.IssueId} could not be read ({commitsFailure}). "
                            + "It is stored without them, so no commit of it is looked for in the commit histories; they are asked for again at the next sync."
                        : $"Jira: the commits among the development links of issue {issue.IssueId} could not be read ({commitsFailure}): "
                            + $"{WhatBecameOf(HeldOutcome.NotWanted, commitsAtFailure)}. It is asked about again at the next sync.");
                }
            }

            if (pullRequests.StoppedBy is not null && commits.StoppedBy is not null)
            {
                break;
            }
        }

        // The issues stored without something are stored by a read that fails, too.
        await SayAsync(storedWithout);

        var (linksFailed, commitsFailed) = (FailureOf(pullRequests, gaveUp), FailureOf(commits, gaveUp));
        var batch = new DevelopmentLinkBatch(reads, links, new RawDevelopmentLinkSource(linksFailed is null ? LinkReadStates.Read : LinkReadStates.Failed, scope) { Commits = commitsFailed is null ? LinkReadStates.Read : LinkReadStates.Failed })
        {
            ReplacesScope = replaces,
            CommitReads = commitReads,
            CommitLinks = commitLinks,
        };
        return linksFailed is null && commitsFailed is null
            ? batch
            : throw new DevelopmentLinksReadStoppedException(Said(linksFailed, commitsFailed) + (stoppedAt is null ? "" : $" {Said(stoppedAt)}"), batch, gaveUp);
    }

    /// <summary>
    /// What became of what the store held of one kind of an issue whose read of that kind failed: refused, not
    /// understood, or not read because the client gave up at the issue (owner decisions D154 and D156).
    /// </summary>
    private enum HeldOutcome
    {
        /// <summary>The kind was not to be asked for of the issue, or was read.</summary>
        NotWanted,

        /// <summary>Kept: the issue has not changed in Jira since it was read.</summary>
        Kept,

        /// <summary>
        /// Kept, and what was kept is a read that listed none of the kind: the store goes on holding that Jira
        /// lists none, and no link or commit is said to be kept.
        /// </summary>
        KeptNoneListed,

        /// <summary>Removed: the issue changed in Jira since it was read.</summary>
        Removed,

        /// <summary>
        /// Removed: the store does not hold the issue's update time it was read at, which a backfill of a build
        /// before owner decision D154 cleared, so whether the issue changed since is not known.
        /// </summary>
        RemovedNotKnownWhetherChanged,

        /// <summary>The store held none of it: never read, its last read failed, or its last read listed none of it.</summary>
        NoneHeld,
    }

    /// <summary>
    /// Whether an issue's last read of a kind, by its stored state, failed: stored without it, or with what the
    /// store held kept (owner decisions D154 and D156), also when a backfill has been run since (owner decision
    /// D160), so that a backfill too asks about such an issue after the others and does not count its failing
    /// again toward three in a row.
    /// </summary>
    private static bool LastReadFailed(string? state) => state is LinkReadStates.Failed or LinkReadStates.Kept or LinkReadStates.KeptBeforeBackfill;

    /// <summary>
    /// What a failed read of a kind did to what the store held of it, when it was not kept: from the held row's
    /// state, the update time it was read at, and whether it listed anything (<paramref name="listedAny"/>). A
    /// read that listed none of the kind leaves nothing to remove, and nothing is said to be removed.
    /// </summary>
    private static HeldOutcome Removed(string? state, DateTimeOffset? readAt, bool listedAny) =>
        state is null or LinkReadStates.Failed || !listedAny ? HeldOutcome.NoneHeld
        : readAt is null ? HeldOutcome.RemovedNotKnownWhetherChanged
        : HeldOutcome.Removed;

    /// <summary>The issue a read stopped at when the client gave up, and what became of each kind of it.</summary>
    private sealed record StoppedAt(string IssueId, HeldOutcome Links, HeldOutcome Commits);

    /// <summary>
    /// What the console says of the issue a read stopped at (owner decision D154): its ID, as every message
    /// of this collector about an issue names it (owner decision D161), and of each kind that was not read whether what the store held of
    /// it was kept or removed, or that there was none. The issue is asked about again either way.
    /// </summary>
    private static string Said(StoppedAt stoppedAt) => WhatBecameOf(stoppedAt.Links, stoppedAt.Commits) is { Length: > 0 } said
        ? $"The read stopped at issue {stoppedAt.IssueId}: {said}. It is asked about again at the next sync."
        : $"The read stopped at issue {stoppedAt.IssueId}. It is asked about again at the next sync.";

    /// <summary>
    /// Of each kind that could not be read of an issue, whether what the store held of it was kept or removed,
    /// and why, or that there was none (owner decisions D154 and D156); empty when neither was wanted. Removed
    /// "since the issue changed" only where that is known: a backfill of a build before D154 cleared the time
    /// a read was of.
    /// </summary>
    private static string WhatBecameOf(HeldOutcome links, HeldOutcome commits)
    {
        var kinds = new[] { ("linked pull requests", links), ("linked commits", commits) };
        string Named(HeldOutcome outcome) => string.Join(" and the ", kinds.Where(kind => kind.Item2 == outcome).Select(kind => kind.Item1));
        bool Any(HeldOutcome outcome) => kinds.Any(kind => kind.Item2 == outcome);
        return string.Join("; ", new[]
        {
            Any(HeldOutcome.Kept) ? $"the {Named(HeldOutcome.Kept)} the store held of it are kept, since the issue has not changed in Jira since they were read" : null,
            Any(HeldOutcome.KeptNoneListed)
                ? $"that Jira listed no {Named(HeldOutcome.KeptNoneListed).Replace(" and the ", " and no ", StringComparison.Ordinal)} of it is kept, since the issue has not changed in Jira since it last gave them"
                : null,
            Any(HeldOutcome.Removed) ? $"the {Named(HeldOutcome.Removed)} the store held of it are removed, since the issue changed in Jira since they were read" : null,
            Any(HeldOutcome.RemovedNotKnownWhetherChanged)
                ? $"the {Named(HeldOutcome.RemovedNotKnownWhetherChanged)} the store held of it are removed, since it is not known whether the issue changed in Jira since they were read"
                : null,
            Any(HeldOutcome.NoneHeld) ? $"it is stored without its {Named(HeldOutcome.NoneHeld).Replace(" and the ", " and its ", StringComparison.Ordinal)}" : null,
        }.OfType<string>());
    }

    /// <summary>How the read of one kind failed, with what a message needs to say so.</summary>
    /// <param name="Form">The third failure in a row, a client that gave up, or none of the issues answered.</param>
    /// <param name="Cause">What the failure that stopped it said; empty when none of the issues was answered.</param>
    /// <param name="IssueId">The issue of the third failure in a row; null in the other forms.</param>
    private sealed record KindFailure(Kind Kind, KindFailureForm Form, string Cause, int Read, int Of, string? IssueId = null);

    private enum KindFailureForm
    {
        ThirdInARow,
        GaveUp,
        NoneAnswered,
    }

    /// <summary>
    /// Whether, and how, the read of one kind failed. It stopped at its third failure in a row; or the
    /// client gave up while issues were still to be asked about it; or the read came to its end and Jira had
    /// given it of none of the issues it was asked about, which is the endpoint failing for the kind and not
    /// those issues: without this, once every issue is stored as failed none counts toward the three in a
    /// row, and an endpoint that refuses everything of the kind would read as read. The bound is the
    /// owner's (decision D140): three or more asked about and none answered is a failed read; with one or
    /// two asked about and none answered the read counts as finished, those issues are stored as failed,
    /// and the rows are read in part. Only the issues the kind had to be asked for count: an issue whose
    /// summary lists nothing of it is neither asked nor answered for it (owner decision D153). It is applied to each kind for itself (owner decision D145), so a
    /// read in which every pull request answer was given and every commit answer refused is a read of the
    /// pull request links and a failed read of the commits.
    /// </summary>
    private static KindFailure? FailureOf(Kind kind, HostGaveUpException? gaveUp) =>
        kind.StoppedBy is { } said ? new KindFailure(kind, KindFailureForm.ThirdInARow, said, kind.Read, kind.ToRead, kind.StoppedAt)
        : gaveUp is not null && kind.Handled < kind.ToRead ? new KindFailure(kind, KindFailureForm.GaveUp, gaveUp.Message, kind.Read, kind.ToRead)
        : kind.Asked >= MaxUnreadIssuesInARow && kind.Answered == 0 ? new KindFailure(kind, KindFailureForm.NoneAnswered, "", 0, kind.Asked)
        : null;

    /// <summary>
    /// What a read says when a kind failed: what failed and how, what was kept, and what a report says until
    /// it is read. When both kinds failed in the same way, of the same failure and with the same numbers, it
    /// is said once, of the development links: that is a read that failed as a whole, as an endpoint that is
    /// gone makes it. Otherwise each kind that failed is spoken of by its name, and a kind that was read is
    /// not spoken of at all: nothing here says that links were not read which were.
    /// </summary>
    private static string Said(KindFailure? links, KindFailure? commits)
    {
        static string Of(KindFailure failure) => $"{failure.Read.ToString(CultureInfo.InvariantCulture)} of {failure.Of.ToString(CultureInfo.InvariantCulture)} issues";
        static string Kept(string what, KindFailure failure) => $"The {what} of {Of(failure)} were read before that and are stored, and the next sync reads the rest.";
        // Of the issues none of which was answered, each has a line of its own above. Where the store kept what
        // it held of some of them (owner decision D156), those lines say which, and "stored without" is not
        // said of them all.
        static string Sentence(string what, KindFailure failure, bool theReadStopped, bool someKept) => failure.Form switch
        {
            KindFailureForm.ThirdInARow =>
                $"{failure.Cause} Issue {failure.IssueId} was the third issue in a row whose {what} could not be read, so {(theReadStopped ? "the read was stopped" : "no more of them were asked for in this read")}. {Kept(what, failure)}",
            KindFailureForm.GaveUp => $"{failure.Cause} {Kept(what, failure)}",
            _ => $"Jira was asked for the {what} of {failure.Of.ToString(CultureInfo.InvariantCulture)} issues and gave none of them, so the read of them failed. "
                + (someKept
                    ? "Each is asked about again at the next sync, and the lines above say what the store kept of each."
                    : $"Each is stored without {(theReadStopped ? "its links" : "them")} and is asked about again at the next sync."),
        };

        // What a report says of a kind whose read failed, and until when. Under its table of what was
        // read, every sprint's report says that the kind's last read failed, for as long as that is the
        // kind's state: until a read of it ends without failing. That holds whichever way the read failed.
        // It does not say more: which rows are read in part is a matter of the issues the kind is not
        // held for, each in its own sprint (owner decision D138), during a failed read and after a read
        // that ended with one or two issues unanswered (owner decision D140) alike.
        const string LinksUntil = "Until a read of the pull requests Jira lists ends without failing, a report says that their last read failed.";
        const string CommitsUntil = "Until a read of the commits Jira lists ends without failing, a report says that their last read failed.";
        const string BothUntil = "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.";

        if (links is not null && commits is not null && (links.Form, links.Cause, links.Read, links.Of, links.IssueId) == (commits.Form, commits.Cause, commits.Read, commits.Of, commits.IssueId))
        {
            return $"{Sentence("development links", links, theReadStopped: true, links.Kind.KeptAny || commits.Kind.KeptAny)} {BothUntil}";
        }

        // One client that gave up while both kinds had issues left is one cause, said once, with what was kept of each.
        if (links is { Form: KindFailureForm.GaveUp } && commits is { Form: KindFailureForm.GaveUp })
        {
            return $"{links.Cause} The {links.Kind.Name} of {Of(links)} and the {commits.Kind.Name} of {Of(commits)} were read before that and are stored, and the next sync reads the rest. "
                + $"{LinksUntil} {CommitsUntil}";
        }

        return string.Join(' ', new[]
        {
            links is null ? null : Sentence(links.Kind.Name, links, theReadStopped: false, links.Kind.KeptAny),
            commits is null ? null : Sentence(commits.Kind.Name, commits, theReadStopped: false, commits.Kind.KeptAny),
            links is null ? null : LinksUntil,
            commits is null ? null : CommitsUntil,
        }.OfType<string>());
    }

    private async Task SayAsync(IEnumerable<string> notices)
    {
        foreach (var notice in notices)
        {
            await _notices.WriteLineAsync(notice);
        }
    }

    /// <summary>
    /// The pull requests of configured repositories that Jira lists for one issue, and whether it lists one
    /// of any other repository. The records are asked for under each connected tool the summary names for
    /// pull requests, by the name the summary itself gives the tool: asked under any other name, Jira
    /// answers with an empty list and no error, which would read as an issue without links. So an answer
    /// that gives no pull request where the summary counted some is not understood, and is never taken for
    /// none.
    /// </summary>
    private async Task<(IReadOnlyList<RawPullRequestLink> Links, bool OutsideScope)> PullRequestLinksOfAsync(HostClient jira, string issueId, IReadOnlyList<string> tools, CancellationToken cancellationToken)
    {
        var links = new HashSet<RawPullRequestLink>();
        var outsideScope = false;
        foreach (var tool in tools)
        {
            using var detail = await jira.GetAsync(
                $"rest/dev-status/latest/issue/detail?issueId={issueId}&applicationType={Uri.EscapeDataString(tool)}&dataType={PullRequests}", cancellationToken);
            // An address on a configured server that is no pull request's in a form the tool reads is not
            // understood either (PullRequestAddresses.Resolve): it is neither a link nor a pull request somewhere else.
            foreach (var named in Read("development detail", () => PullRequestAddressesIn(detail.RootElement).Select(_addresses.Resolve).ToList()))
            {
                if (named is var (host, repository, number))
                {
                    links.Add(new RawPullRequestLink(issueId, host, repository, number));
                }
                else
                {
                    outsideScope = true;
                }
            }
        }

        return ([.. links], outsideScope);
    }

    /// <summary>
    /// The commits Jira lists for one issue, asked for under each connected tool the summary names for
    /// them, as the pull requests are under theirs. They are listed by the repository each is in. Which
    /// repository that is does not matter to the search, which is by the SHA alone in every history the
    /// store holds: a commit keeps its SHA when its repository is moved to another host. One commit under
    /// two tools is one commit.
    /// </summary>
    private static async Task<IReadOnlyList<RawCommitLink>> CommitsOfAsync(HostClient jira, string issueId, IReadOnlyList<string> tools, CancellationToken cancellationToken)
    {
        var commits = new HashSet<RawCommitLink>();
        foreach (var tool in tools)
        {
            using var detail = await jira.GetAsync(
                $"rest/dev-status/latest/issue/detail?issueId={issueId}&applicationType={Uri.EscapeDataString(tool)}&dataType={Repositories}", cancellationToken);
            foreach (var sha in Read("development detail", () => CommitsIn(detail.RootElement)))
            {
                commits.Add(new RawCommitLink(issueId, sha));
            }
        }

        return [.. commits];
    }

    /// <summary>
    /// The connected tools the summary says have something of one kind for the issue (pull requests, or
    /// repositories with commits), each by the name the summary gives it (a key of <c>byInstanceType</c>),
    /// which is what the detail is asked under. A summary without the kind is not understood: it is not a
    /// summary that counts none.
    /// </summary>
    private static IReadOnlyList<string> ToolsWith(JsonElement summary, string kind)
    {
        RequireNoErrors(summary, "errors");
        RequireNoErrors(summary, "configErrors");
        var ofTheKind = summary.GetProperty("summary").GetProperty(kind);
        var tools = ofTheKind.GetProperty("byInstanceType").EnumerateObject()
            .Where(tool => tool.Value.GetProperty("count").GetInt32() > 0)
            .Select(tool => tool.Name)
            .ToList();

        // The name goes into a request's address and, with it, into a message: nothing but an identifier may travel in it.
        if (tools.Any(tool => tool.Length == 0 || !tool.All(character => char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.')))
        {
            throw new FormatException("A connected tool's name is not an identifier.");
        }

        // Some counted and no tool named for them: there is nothing to ask under, and that is not none.
        return tools.Count > 0 || ofTheKind.GetProperty("overall").GetProperty("count").GetInt32() == 0
            ? tools
            : throw new FormatException($"The summary counts something of the kind {kind} and names no tool that has it.");
    }

    /// <summary>
    /// The SHA of each commit in a detail answer for the kind <see cref="Repositories"/>, in lower case:
    /// <c>id</c> of each of <c>repositories[].commits[]</c>. That shape is the one Atlassian's knowledge base
    /// shows for Data Center; none is documented for Jira Cloud, and the owner accepted building on it
    /// (decision D141): an answer in any other shape fails the read of that issue's commits and is never
    /// taken for an issue without commits, and the real shape is checked against the real site before the
    /// commit candidates are relied on. Nothing else of a commit or of its repository is
    /// read. A SHA is compared whole with the SHAs the hosts give, so only a whole one is taken: forty
    /// hexadecimal digits, or sixty-four. Anything else in its place is not understood, since a shortened
    /// SHA (the record's <c>displayId</c> is one) would be found in no history and read as a commit no pull
    /// request holds.
    /// </summary>
    private static IReadOnlyList<string> CommitsIn(JsonElement detail)
    {
        RequireNoErrors(detail, "errors");
        var commits = detail.GetProperty("detail").EnumerateArray()
            .SelectMany(tool => tool.GetProperty("repositories").EnumerateArray())
            .SelectMany(repository => repository.GetProperty("commits").EnumerateArray())
            .Select(commit => JiraJson.Text(commit, "id"))
            .ToList();
        if (commits.Any(sha => sha.Length is not (40 or 64) || !sha.All(char.IsAsciiHexDigit)))
        {
            throw new FormatException("A commit's ID is not a whole SHA.");
        }

        return commits.Count > 0 ? [.. commits.Select(sha => sha.ToLowerInvariant())] : throw new FormatException("The detail gives no commit where the summary counted some.");
    }

    /// <summary>The address of each pull request in a detail answer. Nothing else of a record is read.</summary>
    private static IReadOnlyList<string> PullRequestAddressesIn(JsonElement detail)
    {
        RequireNoErrors(detail, "errors");
        var addresses = detail.GetProperty("detail").EnumerateArray()
            .SelectMany(tool => tool.GetProperty("pullRequests").EnumerateArray())
            .Select(pullRequest => JiraJson.Text(pullRequest, "url"))
            .ToList();
        return addresses.Count > 0 ? addresses : throw new FormatException("The detail gives no pull request where the summary counted some.");
    }

    /// <summary>
    /// An answer that carries errors of its own beside its data is not a whole list: Jira could not reach a
    /// connected tool, say. What it then lists is not taken for all there is.
    /// </summary>
    private static void RequireNoErrors(JsonElement answer, string name)
    {
        if (JiraJson.Optional(answer, name) is { } errors && errors.GetArrayLength() > 0)
        {
            throw new FormatException($"The answer carries {name}.");
        }
    }

    /// <summary>Reads one of Jira's answers; one in a shape the tool does not know fails that issue's read. The message names only the kind of failure, never a value from the answer.</summary>
    private static T Read<T>(string what, Func<T> parse)
    {
        try
        {
            return parse();
        }
        catch (Exception exception) when (exception is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new UserFacingException($"Jira's {what} answered in a shape this tool does not understand ({exception.GetType().Name}).", exception);
        }
    }
}
