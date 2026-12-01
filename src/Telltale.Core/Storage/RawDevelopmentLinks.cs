using System.Text.Json.Serialization;

namespace Telltale.Core.Storage;

/// <summary>
/// What the last read of the pull requests among one issue's development links in Jira came to (owner
/// decision D121): one row per issue that was asked about them. The links themselves are
/// <see cref="RawPullRequestLink"/> rows. The commits Jira lists for the issue are read beside them and on
/// their own (<see cref="RawIssueCommitRead"/>; owner decision D142): this row says nothing of them.
/// </summary>
/// <param name="State">One of <see cref="LinkReadStates"/>.</param>
/// <param name="IssueUpdated">
/// The issue's own update time (<see cref="RawIssue.Updated"/>) when its links were read. An issue that
/// changed since is asked about again, and so is every issue after a backfill (owner decision D137), whose
/// rows a backfill marks <see cref="LinkReadStates.ReadBeforeBackfill"/> (or, of a kept row,
/// <see cref="LinkReadStates.KeptBeforeBackfill"/>) and keeps with this time, and every
/// issue of the active sprint at every sync (owner decision D159). So the stored links are as of each issue's
/// last change: a link made without moving that time to an issue in no active sprint is seen at the next
/// backfill at the latest. Null for a row a backfill of an earlier build cleared.
/// </param>
/// <param name="PullRequestOutsideScope">
/// Jira lists for the issue a pull request that is of no configured repository. Nothing of such a pull
/// request is kept: not its repository, not its number, not its address. It is why an issue without an
/// attributed pull request may still have one, where the tool does not read.
/// </param>
public sealed record RawIssueLinkRead(string IssueId, string State, DateTimeOffset? IssueUpdated, bool PullRequestOutsideScope)
{
    /// <summary>
    /// The place of this read among all reads of an issue's links, counted upward from 1 by the reads
    /// themselves; 0 for a row written before the store kept it. An issue asked about its pull requests and
    /// its commits at once has one place for both. The issues of which a read failed are asked about in this
    /// order, the one asked longest ago first, so that an issue at which a read stops every time is the last
    /// of them and cannot keep another from getting its turn. It says nothing of the issue and no figure
    /// rests on it: it is left out of what identifies the raw data, so a read that only fails again as
    /// before does not ask for a derive.
    /// </summary>
    [JsonIgnore]
    public long Attempt { get; init; }

    /// <summary>Whether the issue need not be asked about its links: the store holds them as Jira listed them for the issue as it is now, read and not changed since.</summary>
    public bool IsCurrentFor(RawIssue issue) => State == LinkReadStates.Read && IssueUpdated == issue.Updated;

    /// <summary>
    /// Whether what the store holds of the issue's links is as of its last change, which is what the numbers
    /// rest on: read and not changed since, or kept by a read that gave up at the issue, or whose answer Jira
    /// refused or gave in a shape the tool does not read, while it had not changed since (owner decisions
    /// D154 and D156). Such an issue is asked about again all the same.
    /// </summary>
    public bool IsHeldFor(RawIssue issue) => State is (LinkReadStates.Read or LinkReadStates.Kept) && IssueUpdated == issue.Updated;

    /// <summary>
    /// Whether the store holds a read of the issue's links that the issue has not changed since: what a read
    /// that gives up at the issue, or whose answer of them Jira refuses or gives in a shape the tool does not
    /// read, keeps (owner decisions D154 and D156), also after a backfill. A failed read holds nothing.
    /// </summary>
    public bool UnchangedSinceRead(RawIssue issue) =>
        State is (LinkReadStates.Read or LinkReadStates.Kept or LinkReadStates.ReadBeforeBackfill or LinkReadStates.KeptBeforeBackfill) && IssueUpdated == issue.Updated;
}

/// <summary>
/// What the last read of the commits Jira lists for one issue came to (owner decisions D121 and D142): one
/// row per issue that was asked about them. The commits themselves are <see cref="RawCommitLink"/> rows. It
/// is a read of its own beside <see cref="RawIssueLinkRead"/>: either can fail without the other, each keeps
/// what it read, and each is asked for again by its own state.
/// </summary>
/// <param name="State">One of <see cref="LinkReadStates"/>, as of <see cref="RawIssueLinkRead.State"/>.</param>
/// <param name="IssueUpdated">The issue's own update time when its commits were read (as <see cref="RawIssueLinkRead.IssueUpdated"/>).</param>
public sealed record RawIssueCommitRead(string IssueId, string State, DateTimeOffset? IssueUpdated)
{
    /// <summary>The place of this read among all reads of an issue's links (<see cref="RawIssueLinkRead.Attempt"/>); left out of what identifies the raw data.</summary>
    [JsonIgnore]
    public long Attempt { get; init; }

    /// <summary>Whether the issue need not be asked about its commits: the store holds them as Jira listed them for the issue as it is now, read and not changed since.</summary>
    public bool IsCurrentFor(RawIssue issue) => State == LinkReadStates.Read && IssueUpdated == issue.Updated;

    /// <summary>Whether what the store holds of the issue's commits is as of its last change (as <see cref="RawIssueLinkRead.IsHeldFor"/>).</summary>
    public bool IsHeldFor(RawIssue issue) => State is (LinkReadStates.Read or LinkReadStates.Kept) && IssueUpdated == issue.Updated;

    /// <summary>Whether the store holds a read of the issue's commits that the issue has not changed since (as <see cref="RawIssueLinkRead.UnchangedSinceRead"/>).</summary>
    public bool UnchangedSinceRead(RawIssue issue) =>
        State is (LinkReadStates.Read or LinkReadStates.Kept or LinkReadStates.ReadBeforeBackfill or LinkReadStates.KeptBeforeBackfill) && IssueUpdated == issue.Updated;
}

/// <summary>
/// The values of <see cref="RawIssueLinkRead.State"/> and <see cref="RawIssueCommitRead.State"/>, and of
/// <see cref="RawDevelopmentLinkSource.State"/> and <see cref="RawDevelopmentLinkSource.Commits"/>.
/// </summary>
public static class LinkReadStates
{
    /// <summary>Jira answered, and what the store holds is what it listed, however little: an empty answer is a read.</summary>
    public const string Read = "read";

    /// <summary>
    /// Asked for and not given: Jira refused or failed the request, or its answer was not understood. Of an
    /// issue: none of its links is stored, and they are asked for again at the next sync. Of the source: the
    /// read stopped part-way, or it came to its end and Jira had given the links of none of the three or
    /// more issues it was asked about (owner decision D140); the issues it came to are stored either way.
    /// </summary>
    public const string Failed = "failed";

    /// <summary>Of the commits as a source only: the store was written before commits were read at all.</summary>
    public const string NotRead = "not read";

    /// <summary>
    /// Of an issue only: read, and a backfill has been run since, which has every issue asked about again
    /// (owner decision D137). What the store holds stays until the issue is read again; it is not what the
    /// numbers rest on until then.
    /// </summary>
    public const string ReadBeforeBackfill = "read before backfill";

    /// <summary>
    /// Of an issue only: a read of it failed (the client gave up at the issue, or Jira refused its answer or
    /// gave it in a shape the tool does not read), and the issue had not changed in Jira since what the store
    /// holds of it was read (owner decisions D154 and D156). That is kept, is as of the issue's last change,
    /// and is what the numbers rest on; the issue is asked about again at the next read, after the others, as
    /// an issue whose read failed is, and its failing again is not counted toward three failures in a row.
    /// A backfill marks it <see cref="KeptBeforeBackfill"/>.
    /// </summary>
    public const string Kept = "kept";

    /// <summary>
    /// Of an issue only: kept (<see cref="Kept"/>), and a backfill has been run since, which has every issue
    /// asked about again (owner decision D137). As <see cref="ReadBeforeBackfill"/>, it is not what the numbers
    /// rest on until the issue is read again, and it is kept again if a read of the unchanged issue fails. As
    /// <see cref="Kept"/>, the issue's last read failed: the backfill asks about it after the others, and its
    /// failing again is not counted toward three failures in a row (owner decision D160).
    /// </summary>
    public const string KeptBeforeBackfill = "kept before backfill";
}

/// <summary>
/// A pull request of a configured repository that Jira lists among an issue's development links (owner
/// decisions D119 and D121): the issue's ID and the pull request's identity in the store. This is all that is
/// kept of a link: no title, branch name or address, and nothing of the people Jira names with it. The pull
/// request need not be in the store. A link to a branch, a repository or a commit is no such link.
/// </summary>
public sealed record RawPullRequestLink(string IssueId, string Host, string Repository, long Number);

/// <summary>
/// A commit that Jira lists among an issue's development links (owner decisions D120 and D121; the spec's
/// "Shared SHA"): the issue's ID and the commit's SHA, in lower case. This is all that is kept of it: not the
/// repository Jira names for it, not its address, not its author time as Jira gives it, nothing of who wrote
/// it and no message. The SHA is looked for in the commit histories the store holds
/// (<see cref="RawPullRequestCommit"/>); a pull request that holds it is a candidate for the issue, and a
/// shared commit alone never attributes it (GLOSSARY: Issue). The commit need not be in any stored history.
/// </summary>
public sealed record RawCommitLink(string IssueId, string Sha);

/// <summary>What the last read of Jira's development links came to. The store has none while they were never read.</summary>
/// <param name="State">One of <see cref="LinkReadStates"/>: read, or failed in one of the two ways <see cref="LinkReadStates.Failed"/> names.</param>
/// <param name="Scope">
/// The configured pull request hosts and repositories the stored links were matched against
/// (<c>PullRequestAddresses.Scope</c>). Under another scope a link to a repository that is configured now may
/// have been taken for one outside it, so nothing stored is kept and every issue is asked about again.
/// </param>
public sealed record RawDevelopmentLinkSource(string State, string Scope)
{
    /// <summary>
    /// One of <see cref="LinkReadStates"/>: what the last read of the commits Jira lists came to. It is
    /// judged on its own, by the rules <see cref="State"/> is judged by for the pull request links (owner
    /// decisions D140 and D142): one of the two can have failed while the other was read.
    /// </summary>
    public string Commits { get; init; } = LinkReadStates.NotRead;
}

/// <summary>
/// One write of development links: what the read of Jira's links fetched and what it came to, in one
/// transaction. For each issue in <see cref="Issues"/> the stored row and the stored links to pull requests
/// are replaced with the batch's, and for each issue in <see cref="CommitReads"/> the stored row and the
/// stored commits; the rows of other issues stay, unless the batch replaces them all
/// (<see cref="ReplacesScope"/>). The two kinds are written independently (owner decision D142): an issue
/// can be in one list and not in the other, and then what the store holds of the other kind stays.
/// </summary>
/// <param name="Issues">The issues asked about their pull requests, each with what that read came to.</param>
/// <param name="PullRequestLinks">The links of those issues to pull requests of configured repositories.</param>
/// <param name="Source">What the read came to, and the scope it matched links against.</param>
public sealed record DevelopmentLinkBatch(IReadOnlyList<RawIssueLinkRead> Issues, IReadOnlyList<RawPullRequestLink> PullRequestLinks, RawDevelopmentLinkSource Source)
{
    /// <summary>
    /// Destructive: the stored links were matched against another scope than the batch's, so every stored
    /// row of every issue is removed and the batch is written in their place, in the same transaction.
    /// </summary>
    public bool ReplacesScope { get; init; }

    /// <summary>The issues asked about their commits, each with what that read came to.</summary>
    public IReadOnlyList<RawIssueCommitRead> CommitReads { get; init; } = [];

    /// <summary>The commits Jira lists for the issues of <see cref="CommitReads"/>.</summary>
    public IReadOnlyList<RawCommitLink> CommitLinks { get; init; } = [];
}
