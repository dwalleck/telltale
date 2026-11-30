namespace Telltale.Core.Storage;

/// <summary>
/// The fields kept from a Jira issue (ADR-0002): no summary, description or comment, the
/// assignee only as a salted hash (ADR-0003), and the Jira issue ID. The issue key, which anyone can look up
/// an assignee by, is not kept (owner decision D52) unless the first-commit evidence is turned on, which
/// matches pull requests to issues by it (<see cref="IssueKey"/>; owner decisions D113 and D118).
/// <see cref="SprintIds"/> is what the Sprint field lists now:
/// sprint IDs with a comma between them (<c>41,42</c>), the form a Sprint change has, and empty when the issue is in no sprint. It is
/// null only for an issue stored before the field was fetched, whose sprints are therefore unknown.
/// </summary>
/// <remarks>Every member is named where an issue is built, so a field added later cannot slip into another's place.</remarks>
public sealed record RawIssue
{
    /// <summary>Jira's ID of the issue: digits.</summary>
    public required string IssueId { get; init; }

    public required string IssueTypeId { get; init; }

    public required DateTimeOffset Created { get; init; }

    /// <summary>The status the issue is in now.</summary>
    public required string StatusId { get; init; }

    public required string? ResolutionId { get; init; }

    /// <summary>The current estimate. Null when the issue has none.</summary>
    public required double? StoryPoints { get; init; }

    /// <summary>The assignee as a salted hash (ADR-0003). Null when the issue is unassigned.</summary>
    public required string? AssigneeHash { get; init; }

    public required DateTimeOffset Updated { get; init; }

    /// <summary>What the Sprint field lists now; see the summary.</summary>
    public required string? SprintIds { get; init; }

    /// <summary>
    /// The issue's key (<c>PAY-12</c>), as Jira spells it, kept only by a collection that ran with the
    /// first-commit evidence turned on (owner decision D118); null for an issue fetched without it. With the
    /// evidence on, derive refuses a store in which an issue has none, and a backfill fetches them (D123).
    /// The key is what a pull request's branch name is matched by and goes nowhere else: no metric view,
    /// report, message or anomaly line holds it.
    /// </summary>
    public required string? IssueKey { get; init; }
}

/// <summary>
/// One field change from an issue's changelog. <see cref="Field"/> is one of <see cref="ChangeFields"/>.
/// Status values are status IDs; sprint values are sprint IDs with a comma between them (<c>41,42</c>), as in
/// <see cref="RawIssue.SprintIds"/>; point values are numbers in invariant round-trip form, and null for no estimate.
/// </summary>
public sealed record RawChange(string HistoryId, string IssueId, DateTimeOffset At, string Field, string? From, string? To);

/// <summary>The values of <see cref="RawChange.Field"/>.</summary>
public static class ChangeFields
{
    public const string Status = "status";
    public const string Sprint = "sprint";
    public const string Points = "points";
}

/// <summary>
/// A sprint of the board. <see cref="State"/> is Jira's: one of <see cref="SprintStates"/>. Whether a sprint
/// has started is its state, not its dates: a future sprint may carry planned dates.
/// </summary>
public sealed record RawSprint(string SprintId, long BoardId, string Name, string State, DateTimeOffset? Start, DateTimeOffset? PlannedEnd, DateTimeOffset? Completed);

/// <summary>The values of <see cref="RawSprint.State"/>.</summary>
public static class SprintStates
{
    public const string Future = "future";
    public const string Active = "active";
    public const string Closed = "closed";
}

/// <summary>A workflow status: its ID, its current name and Jira's category key for it.</summary>
public sealed record RawStatus(string StatusId, string Name, string Category);

/// <summary>Raw rows: what a collector fetched, or everything the store holds.</summary>
public sealed record RawData(
    IReadOnlyList<RawIssue> Issues,
    IReadOnlyList<RawChange> Changes,
    IReadOnlyList<RawSprint> Sprints,
    IReadOnlyList<RawStatus> Statuses)
{
    /// <summary>The pull requests of every host. A Jira batch carries none: they are written by <see cref="PullRequestBatch"/>.</summary>
    public IReadOnlyList<RawPullRequest> PullRequests { get; init; } = [];

    /// <summary>The classified events of the pull requests.</summary>
    public IReadOnlyList<RawPullRequestEvent> PullRequestEvents { get; init; } = [];

    /// <summary>The closings of pull requests that the store saw and that no longer stand: each was reopened since.</summary>
    public IReadOnlyList<RawPullRequestPastClosure> PullRequestPastClosures { get; init; } = [];

    /// <summary>What the last collection from each pull request host came to.</summary>
    public IReadOnlyList<RawPullRequestHost> PullRequestHosts { get; init; } = [];

    /// <summary>The issue keys found for pull requests, by where each was found. Empty while the first-commit evidence was never on.</summary>
    public IReadOnlyList<RawPullRequestIssueKey> PullRequestIssueKeys { get; init; } = [];

    /// <summary>The commits of the pull requests whose commit history was read. Empty while the first-commit evidence was never on.</summary>
    public IReadOnlyList<RawPullRequestCommit> PullRequestCommits { get; init; } = [];

    /// <summary>What the last read of each issue's development links in Jira came to. Empty while the first-commit evidence was never on.</summary>
    public IReadOnlyList<RawIssueLinkRead> IssueLinkReads { get; init; } = [];

    /// <summary>The pull requests of configured repositories that Jira lists among issues' development links.</summary>
    public IReadOnlyList<RawPullRequestLink> PullRequestLinks { get; init; } = [];

    /// <summary>What the last read of the commits Jira lists for each issue came to. Empty while the first-commit evidence was never on.</summary>
    public IReadOnlyList<RawIssueCommitRead> IssueCommitReads { get; init; } = [];

    /// <summary>The commits Jira lists among issues' development links, each as the issue's ID and the SHA.</summary>
    public IReadOnlyList<RawCommitLink> CommitLinks { get; init; } = [];

    /// <summary>What the last read of Jira's development links came to; null while they were never read.</summary>
    public RawDevelopmentLinkSource? DevelopmentLinkSource { get; init; }
}

/// <summary>
/// One write to the raw tables: the rows a collector fetched and everything the store must do with them in
/// the same transaction. The store reads back <see cref="RawData"/>, never this.
/// </summary>
/// <param name="Rows">The rows fetched. They are added to the stored rows, replacing those with the same Jira IDs.</param>
/// <param name="Reached">The collector's watermark once the rows are written: no batch is written without saying how far it reaches.</param>
/// <param name="SaltFingerprint">
/// The fingerprint (<c>IdentityHash.SaltFingerprint</c>) of the salt the rows' person hashes were made with.
/// The store records it, and refuses a batch whose salt is not the one its other rows were hashed with,
/// unless the batch replaces them all.
/// </param>
public sealed record RawBatch(RawData Rows, Watermark Reached, string SaltFingerprint)
{
    /// <summary>
    /// The IDs of issues the collector saw and found out of scope (epics, sub-tasks, types above epic level).
    /// Writing the batch deletes whatever the store holds of them, since an issue stored while it was in scope
    /// can be converted later (owner decision D13).
    /// </summary>
    public IReadOnlyList<string> OutOfScopeIssueIds { get; init; } = [];

    /// <summary>
    /// Destructive: the rows are all the source holds (a backfill; owner decision D4), so every issue, change
    /// and sprint the store holds is removed and the rows are written in their place. Statuses are reference
    /// data (an ID's name) and are added and updated, never removed: stored history can name a status the
    /// source no longer lists.
    /// </summary>
    public bool ReplacesEverything { get; init; }

    /// <summary>
    /// Destructive: the batch is a backfill's and was fetched with the first-commit evidence turned off, so
    /// nothing of that evidence may be left in the store (owner decision D128). With the issues, which the
    /// batch replaces without their keys, go the issue keys found for pull requests and the commits of every
    /// pull request, of every host, and everything read of Jira's development links, the commits Jira lists
    /// for an issue included; each pull request is
    /// then one whose commits were not read, and no host one whose branch names were looked at. The pull
    /// requests themselves stay, as after any backfill.
    /// A pull request host's own batch cannot do this: it writes only the pull requests the host lists, and
    /// a host that is no longer configured writes none.
    /// </summary>
    public bool RemovesFirstCommitEvidence { get; init; }
}

/// <summary>How many issues, sprints and changes the raw tables hold.</summary>
public sealed record RawCounts(long Issues, long Sprints, long Changes);
