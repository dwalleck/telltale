using Telltale.Core.Configuration;
using Telltale.Core.Storage;

namespace Telltale.Core.Derive;

/// <summary>
/// The first-commit evidence (GLOSSARY: First attributed PR commit): for each delivered issue, the earliest
/// commit author time on the pull request that was opened first among its attributed pull requests opened by
/// the delivery moment, set beside the issue's first entry into a work status. It is a second reading beside
/// the board's: nothing here changes a Jira timestamp, a treatment or a cycle time, and nothing above in
/// derive reads it.
/// </summary>
/// <remarks>
/// Which pull requests are an issue's is <see cref="IssueAttribution"/>'s. Which of them is the first, what
/// its history gives, what a tie on the earliest opening gives, what is done with a first commit time after
/// the delivery, what a later pull request still shows and why an issue has no first commit time are decided here. The population is every
/// delivered issue whose type the setting does not leave out, whether or not anything is attributed to it.
/// </remarks>
public static class FirstCommitEvidence
{
    /// <summary>A delivered issue as derive hands it over: when it was delivered, and its first entry into a work status before any treatment (null when it never entered one).</summary>
    public sealed record DeliveredIssue(RawIssue Issue, DateTimeOffset DeliveredAt, DateTimeOffset? FirstWorkEntry);

    /// <summary>
    /// Stops while an issue in the store has no key (owner decision D123): it was fetched before the evidence
    /// was turned on, no branch name can be matched to it, and it would be counted as an issue without a pull
    /// request. A sync does not fetch an old issue again, so only a backfill gives it its key.
    /// </summary>
    public static void RequireIssueKeys(IReadOnlyList<RawIssue> issues)
    {
        var withoutKey = IssuesWithoutKey(issues);
        if (withoutKey > 0)
        {
            throw new UserFacingException(withoutKey == 1
                ? $"{FetchedWithoutKey(withoutKey)} and no pull request can be matched to it. Run backfill to fetch it again. No figures were derived."
                : $"{FetchedWithoutKey(withoutKey)} and no pull request can be matched to them. Run backfill to fetch them again. No figures were derived.");
        }
    }

    /// <summary>How many of <paramref name="issues"/> have no key: with the evidence on, derive stops while there is one (<see cref="RequireIssueKeys"/>).</summary>
    public static int IssuesWithoutKey(IReadOnlyList<RawIssue> issues) => issues.Count(issue => issue.IssueKey is null);

    /// <summary>
    /// What a command that tells the owner to run derive adds while <paramref name="withoutKey"/> issues have
    /// no key and the evidence is on: derive would stop, so the backfill comes first. It follows a refusal
    /// that ends by naming derive, and makes that advice true on this path. It does not say that only a
    /// backfill helps: an issue fetched without its key while the setting was off, within the days a sync
    /// goes back over (owner decision D26), is fetched again with it by the next sync.
    /// </summary>
    public static string BackfillBeforeDerive(int withoutKey) =>
        $"Before derive, run backfill: {FetchedWithoutKey(withoutKey)}, and derive stops until {(withoutKey == 1 ? "it is" : "they are")} fetched again, as a backfill fetches every issue.";

    /// <summary>The start of both messages: how many issues have no key and why.</summary>
    private static string FetchedWithoutKey(int withoutKey) => withoutKey == 1
        ? $"1 issue in the store was fetched before {FirstCommitEvidenceSettings.Name} was turned on, so its key is not stored"
        : $"{withoutKey} issues in the store were fetched before {FirstCommitEvidenceSettings.Name} was turned on, so their keys are not stored";

    /// <summary>
    /// Everything derive builds of the evidence in one pass: the issues, the pull requests attributed to
    /// them, and the pull requests that hold a commit Jira lists for one of them
    /// (<see cref="SharedCommitCandidates"/>), each with whether it is that issue's by a key or a link as
    /// well. The candidate rows are what the counts on <see cref="FirstCommitIssue"/> are counts of, and
    /// both are made here, from one attribution and one search.
    /// </summary>
    public sealed record Evidence(IReadOnlyList<FirstCommitIssue> Issues, IReadOnlyList<FirstCommitPullRequest> PullRequests, IReadOnlyList<FirstCommitCandidate> Candidates)
    {
        /// <summary>The routes by which a pull request names each of the issues, attributed or not (<see cref="IssueAttribution.RoutesNaming"/>).</summary>
        public IReadOnlyList<FirstCommitIssueRoute> IssueRoutes { get; init; } = [];
    }

    /// <summary>
    /// The evidence of every issue in <paramref name="delivered"/> that is not of a type
    /// <paramref name="settings"/> leaves out, and of every pull request attributed to one of them.
    /// </summary>
    public static (IReadOnlyList<FirstCommitIssue> Issues, IReadOnlyList<FirstCommitPullRequest> PullRequests) Of(
        RawData raw,
        FirstCommitEvidenceSettings settings,
        IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost,
        IReadOnlyList<DeliveredIssue> delivered,
        string? linkScope = null)
    {
        var evidence = WithCandidatesOf(raw, settings, repositoriesByHost, delivered, linkScope);
        return (evidence.Issues, evidence.PullRequests);
    }

    /// <summary>
    /// The evidence of every issue in <paramref name="delivered"/> that is not of a type
    /// <paramref name="settings"/> leaves out, of every pull request attributed to one of them, and of every
    /// pull request that is a candidate for one of them.
    /// </summary>
    /// <param name="linkScope">
    /// What a pull request's address is matched against now: the configured hosts and repositories
    /// (<c>PullRequestAddresses.Scope</c>). While the stored links of Jira were matched against another, a
    /// link into a repository configured since may have been taken for one outside the configured
    /// repositories, so they are held for no issue until they are read again (<see cref="MatchedElsewhere"/>).
    /// Null takes them as matched against the scope there is.
    /// </param>
    public static Evidence WithCandidatesOf(
        RawData raw,
        FirstCommitEvidenceSettings settings,
        IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost,
        IReadOnlyList<DeliveredIssue> delivered,
        string? linkScope = null)
    {
        var linksMatchedElsewhere = MatchedElsewhere(raw, linkScope);
        var attributed = IssueAttribution.Of(raw, repositoriesByHost);
        var sharedCommits = SharedCommitCandidates.Of(raw, repositoriesByHost);
        var commits = raw.PullRequestCommits.ToLookup(commit => (commit.Host, commit.Repository, commit.Number));
        var linkReads = raw.IssueLinkReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        var commitReads = raw.IssueCommitReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        var issues = new List<FirstCommitIssue>();
        var pullRequests = new List<FirstCommitPullRequest>();
        var candidateRows = new List<FirstCommitCandidate>();
        var issueRoutes = new List<FirstCommitIssueRoute>();
        foreach (var (issue, deliveredAt, firstWorkEntry) in delivered.Where(one => !settings.ExcludedIssueTypeIds.Contains(one.Issue.IssueTypeId)))
        {
            var its = attributed[issue.IssueId].ToList();

            // The pull requests that hold a commit Jira lists for the issue are candidates and nothing more
            // (GLOSSARY: Issue): none is added to the issue's pull requests, so none is counted, selected or
            // asked for a time below. They only say why an issue without a pull request has none.
            var candidates = sharedCommits[issue.IssueId].ToList();

            // Those of them that are the issue's own by a key or a link: the shared commit agrees with that
            // route. This is the one place that says which, for the count and for the rows.
            var corroborating = candidates.Intersect(its).ToHashSet();
            candidateRows.AddRange(candidates.Select(candidate => new FirstCommitCandidate(issue.IssueId, candidate.Host, candidate.Repository, candidate.Number, Attributed: corroborating.Contains(candidate))));

            // Opened by the delivery: at that very moment counts. The first pull request is chosen by when
            // it was opened and by nothing else: not by its commits, its state or its number.
            var openedByDelivery = its.Where(pullRequest => pullRequest.Opened <= deliveredAt).ToList();
            var firstOpened = openedByDelivery.Count == 0 ? [] : openedByDelivery.Where(pullRequest => pullRequest.Opened == openedByDelivery.Min(other => other.Opened)).ToList();
            var first = firstOpened is [var only] ? only : null;

            // A tie on the earliest opening is never broken, by number or by anything else. The tied pull
            // requests give the first commit time together only when the history of every one of them
            // gives an earliest author time and it is the same moment: then it is that moment whichever of
            // them is looked at, and the issue has it once.
            var tiedEarliest = firstOpened.Select(pullRequest => EarliestCommit(pullRequest, commits)).Distinct().ToList();
            var tiedAgree = firstOpened.Count > 1 && tiedEarliest is [not null];

            // Jira lists for the issue alone a pull request that the store does not hold (owner decisions D136
            // and D149: one it lists for two issues or more is no one's). When it was opened is not known, so it may be the one opened first, and its history
            // is not known either: no collected pull request is the issue's first one then, and none can
            // supply the first commit time (GLOSSARY: First attributed PR commit). The collected ones can
            // still show work observed by a date, by the rule below.
            var firstNotHeld = attributed.LinkedToAPullRequestNotHeld(issue.IssueId);
            if (firstNotHeld)
            {
                (first, tiedAgree) = (null, false);
            }

            DateTimeOffset? firstCommit = null;
            string? reason;
            if (firstNotHeld)
            {
                reason = FirstCommitReasons.MissingHistory;
            }
            else if (its.Count == 0)
            {
                // A pull request that names the issue and another as well says more of the issue than a
                // shared commit does; a candidate the store holds says more than a pull request Jira lists
                // where the tool does not read.
                reason = attributed.ReasonWithout(issue.IssueId) is var without && candidates.Count > 0 && without != FirstCommitReasons.ConflictingAttribution
                    ? FirstCommitReasons.CandidateOnly
                    : without;
            }
            else if (openedByDelivery.Count == 0)
            {
                reason = FirstCommitReasons.PostDeliveryOnly;
            }
            else if (tiedAgree)
            {
                firstCommit = tiedEarliest[0];
                reason = null;
            }
            else if (first is null)
            {
                reason = FirstCommitReasons.AmbiguousFirstPullRequest;
            }
            else if (first.Commits != PullRequestCommitStates.Read)
            {
                reason = FirstCommitReasons.MissingHistory;
            }
            else
            {
                firstCommit = EarliestCommit(first, commits);
                reason = firstCommit is null ? FirstCommitReasons.UnusableDate : null;
            }

            // A first commit time after the delivery is kept as it is and flagged, and is evidence only: it
            // is compared with nothing, neither moved to the delivery nor given an offset. At the very
            // moment of the delivery is not after it.
            var commitAfterDelivery = firstCommit > deliveredAt;

            // When the first pull request's history gives no time, a pull request opened after it, and still
            // by the delivery, can show that work existed by a known moment: the earliest author time its
            // history gives, which is none unless it was read whole and every commit in it has one (D127),
            // when that time is not after the delivery. It is the weaker fact and is kept apart: it is never
            // the first commit time and gives no offset.
            var workObservedBy = reason is FirstCommitReasons.MissingHistory or FirstCommitReasons.UnusableDate
                ? openedByDelivery.Where(pullRequest => !ReferenceEquals(pullRequest, first)).Select(pullRequest => EarliestCommit(pullRequest, commits)).Where(earliest => earliest <= deliveredAt).Min()
                : null;

            issues.Add(new FirstCommitIssue(
                issue.IssueId,
                firstWorkEntry,
                AttributedPullRequests: its.Count,
                OpenedByDelivery: openedByDelivery.Count,
                firstCommit,
                reason,

                // Kept as it is and flagged: a commit written before the issue existed is not moved to its creation.
                CommitPredatesCreation: firstCommit < issue.Created,

                // Only a pair is compared: neither side is ever filled in from the other.
                OffsetDays: firstCommit is { } commit && firstWorkEntry is { } entry && !commitAfterDelivery ? (commit - entry) / TimeSpan.FromDays(1) : null)
            {
                CommitAfterDelivery = commitAfterDelivery,
                WorkObservedBy = workObservedBy,
                LinkedCommits = sharedCommits.LinkedCommits(issue.IssueId),
                CandidatePullRequests = candidates.Count,
                CorroboratingPullRequests = corroborating.Count,
                CandidateLookup = sharedCommits.LookupOf(issue),
                CandidateSearchWhole = sharedCommits.SearchWasOfEverythingFor(issue),

                // What Jira lists for the issue is held for it or not, each kind for itself (owner
                // decisions D138 and D142): the view makes of it what the issue's own sprint rests on.
                LinksNotHeld = linksMatchedElsewhere || !(linkReads.TryGetValue(issue.IssueId, out var linksRead) && linksRead.IsHeldFor(issue)),
                CommitsNotHeld = !sharedCommits.CommitsCurrentFor(issue),

                // Held, but only because a read of the issue that failed kept what the store held (owner
                // decisions D154 and D156): not read at its last read, which the report's notes on how
                // current the links are must not claim.
                LinksKept = !linksMatchedElsewhere && linkReads.GetValueOrDefault(issue.IssueId) is { State: LinkReadStates.Kept } keptLinks && keptLinks.IsHeldFor(issue),
                CommitsKept = commitReads.GetValueOrDefault(issue.IssueId) is { State: LinkReadStates.Kept } keptCommits && keptCommits.IsHeldFor(issue),
            });
            issueRoutes.AddRange(attributed.RoutesNaming(issue.IssueId).Select(route => new FirstCommitIssueRoute(issue.IssueId, route)));

            pullRequests.AddRange(its.Select(pullRequest => new FirstCommitPullRequest(
                pullRequest.Host,
                pullRequest.Repository,
                pullRequest.Number,
                issue.IssueId,
                pullRequest.Opened,
                OpenedAfterDelivery: pullRequest.Opened > deliveredAt,
                pullRequest.Commits,
                EarliestCommit(pullRequest, commits),
                Selected: ReferenceEquals(pullRequest, first) || (tiedAgree && firstOpened.Contains(pullRequest)))
            { Routes = attributed.RoutesOf(pullRequest) }));
        }

        return new Evidence(issues, pullRequests, candidateRows) { IssueRoutes = issueRoutes };
    }

    /// <summary>
    /// Whether the store's links of Jira were matched against another scope than <paramref name="linkScope"/>:
    /// the configured repositories, or a host's address, changed since they were read. A sync then reads them
    /// all again (<c>JiraDevelopmentLinkCollector</c>), and until it has, none of them says what Jira lists for
    /// an issue under the configuration as it is.
    /// </summary>
    private static bool MatchedElsewhere(RawData raw, string? linkScope) =>
        linkScope is not null && raw.DevelopmentLinkSource is { } source && source.Scope != linkScope;

    /// <summary>
    /// The earliest author time of a pull request's commits, or null when its history does not give one: it
    /// was not read whole (<see cref="PullRequestCommitStates"/>), it lists no commit, or a commit has no
    /// author time, and then none is taken over the rest (owner decision D127).
    /// </summary>
    private static DateTimeOffset? EarliestCommit(RawPullRequest pullRequest, ILookup<(string Host, string Repository, long Number), RawPullRequestCommit> commits)
    {
        var its = commits[(pullRequest.Host, pullRequest.Repository, pullRequest.Number)].ToList();
        return pullRequest.Commits == PullRequestCommitStates.Read && its.Count > 0 && its.All(commit => commit.Authored is not null)
            ? its.Min(commit => commit.Authored)
            : null;
    }

    /// <summary>
    /// What the store holds of each source of the evidence: one row per configured pull request host, in the
    /// order they are configured, after them one for Jira's development links
    /// (<see cref="FirstCommitSources.JiraDevelopmentLinks"/>: the pull requests Jira lists), and last one
    /// for the commits Jira lists (<see cref="FirstCommitSources.JiraCommitLinks"/>), which are a read of
    /// their own (owner decision D142). A host's last collection decides first (never
    /// read, or failed). A host that was read is read in part while a configured repository is not among
    /// those that read went through, or while that read did not look at the pull requests for issue keys
    /// (<see cref="RawPullRequestHost.IssueKeysRead"/>). Each host's row carries the start date its pull
    /// requests were collected under, which is a matter of the sprint and is applied by the view.
    /// <para>
    /// Jira's links are likewise never read, or failed at their last read; and read in part while the store
    /// does not hold some issue's links as they are now (<see cref="RawIssueLinkRead.IsHeldFor"/>): they
    /// could not be read for that issue, or the issue was fetched or changed since they were. The commits
    /// Jira lists have the same four states by their own rows (<see cref="RawIssueCommitRead"/>,
    /// <see cref="RawDevelopmentLinkSource.Commits"/>), whatever became of the pull request links.
    /// </para>
    /// </summary>
    /// <param name="linkScope">What a pull request's address is matched against now, as for <see cref="WithCandidatesOf"/>: Jira's links matched against another are read in part.</param>
    public static IReadOnlyList<FirstCommitSource> Sources(RawData raw, IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost, string? linkScope = null)
    {
        var hosts = raw.PullRequestHosts.ToDictionary(host => host.Host, StringComparer.Ordinal);
        var linkReads = raw.IssueLinkReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        var commitReads = raw.IssueCommitReads.ToDictionary(read => read.IssueId, StringComparer.Ordinal);
        return
        [
            .. repositoriesByHost.Keys.Select((host, index) => new FirstCommitSource(
                host,
                index + 1,
                hosts.GetValueOrDefault(host) switch
                {
                    null => PullRequestCoverageStates.NotRead,
                    { State: not PullRequestHostStates.Read } => PullRequestCoverageStates.FailedRead,
                    { IssueKeysRead: false } => PullRequestCoverageStates.Partial,
                    { Repositories: { } read } when repositoriesByHost[host].Except(read, StringComparer.Ordinal).Any() => PullRequestCoverageStates.Partial,
                    _ => PullRequestCoverageStates.Read,
                },
                hosts.GetValueOrDefault(host)?.CollectFrom)),
            new FirstCommitSource(
                FirstCommitSources.JiraDevelopmentLinks,
                repositoriesByHost.Count + 1,
                raw.DevelopmentLinkSource switch
                {
                    null => PullRequestCoverageStates.NotRead,
                    { State: not LinkReadStates.Read } => PullRequestCoverageStates.FailedRead,
                    _ when MatchedElsewhere(raw, linkScope) => PullRequestCoverageStates.Partial,
                    _ when raw.Issues.Any(issue => !linkReads.TryGetValue(issue.IssueId, out var read) || !read.IsHeldFor(issue)) => PullRequestCoverageStates.Partial,
                    _ => PullRequestCoverageStates.Read,
                },
                CollectFrom: null),
            new FirstCommitSource(
                FirstCommitSources.JiraCommitLinks,
                repositoriesByHost.Count + 2,
                raw.DevelopmentLinkSource switch
                {
                    null or { Commits: LinkReadStates.NotRead } => PullRequestCoverageStates.NotRead,
                    { Commits: not LinkReadStates.Read } => PullRequestCoverageStates.FailedRead,
                    _ when raw.Issues.Any(issue => !commitReads.TryGetValue(issue.IssueId, out var read) || !read.IsHeldFor(issue)) => PullRequestCoverageStates.Partial,
                    _ => PullRequestCoverageStates.Read,
                },
                CollectFrom: null),
        ];
    }
}
