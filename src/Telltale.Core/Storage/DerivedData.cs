using Telltale.Core.Configuration;
using Telltale.Core.Intervals;
using Telltale.Core.Workflow;

namespace Telltale.Core.Storage;

/// <summary>One status interval of one issue. A null <see cref="End"/> means the issue is still in the status.</summary>
public sealed record IssueStatusInterval(string IssueId, string StatusId, DateTimeOffset Start, DateTimeOffset? End);

/// <summary>
/// What derive concluded about one issue. <see cref="CycleEnd"/> is its last move into a done status. It is null when
/// the issue is not done now, and also when it is in a done status but its changelog ends in a status that is not done
/// (owner decision D8) or holds no move into done at all (D9): such an issue is not delivered. <see cref="Delivered"/> says whether that was a delivery: an abandoned issue has a
/// <see cref="CycleEnd"/> but is not delivered. Read <see cref="Delivered"/>, never "has a cycle end", to find deliveries.
/// <see cref="DeliverySprintId"/> is the sprint whose window contains a delivery (null when it fell between
/// sprints, and for every issue that is not delivered).
/// <see cref="ReopenCount"/> is how many times the issue moved out of a done-role status, delivered or not.
/// </summary>
/// <remarks>
/// Built only by <see cref="OfDelivered"/>, <see cref="OfAbandoned"/> and <see cref="OfNotDelivered"/>, one for each
/// outcome, so the members cannot contradict each other: only a delivered issue has a delivery sprint, a cycle
/// time or a point bucket, and only an issue that reached done has a cycle end.
/// </remarks>
public sealed record IssueCycle
{
    private IssueCycle(string issueId, int reopenCount)
    {
        IssueId = issueId;
        ReopenCount = reopenCount;
    }

    public string IssueId { get; }

    public DateTimeOffset? CycleEnd { get; private init; }

    public bool Delivered { get; private init; }

    public string? DeliverySprintId { get; private init; }

    public int ReopenCount { get; }

    /// <summary>
    /// The issue's cycle time. Null when it has none: it is not delivered, or it never entered a work-role status,
    /// or its cycle starts with a brief visit and the treatment for cycle time leaves such cycles out (GLOSSARY:
    /// Treatment; owner decision D85).
    /// </summary>
    public Cycle? Cycle { get; private init; }

    /// <summary>
    /// The story point estimate the issue is grouped by. Set for delivered issues only: null for one that is
    /// unestimated, and for every issue that is not delivered, whatever its estimate.
    /// </summary>
    public double? PointBucket { get; private init; }

    /// <summary>
    /// Whether the issue's cycle starts with a brief visit (GLOSSARY: Brief visit; owner decisions D87 and D90;
    /// <see cref="Cycles.StartsWithBriefVisit"/>). True for delivered issues only, and for none when no status
    /// is listed. It is a flag and nothing else: no duration, no time.
    /// </summary>
    public bool StartsWithBriefVisit { get; private init; }

    /// <summary>
    /// A delivered issue. <paramref name="deliverySprintId"/> is null when the delivery fell between sprints,
    /// <paramref name="cycle"/> when the issue never entered a work-role status or its cycle was left out, and
    /// <paramref name="pointBucket"/> when it is unestimated. <paramref name="startsWithBriefVisit"/> says
    /// whether its cycle starts with a brief visit, which is recorded also when the cycle was left out for it.
    /// </summary>
    public static IssueCycle OfDelivered(string issueId, DateTimeOffset deliveredAt, string? deliverySprintId, Cycle? cycle, double? pointBucket, int reopenCount, bool startsWithBriefVisit) =>
        new(issueId, reopenCount) { CycleEnd = deliveredAt, Delivered = true, DeliverySprintId = deliverySprintId, Cycle = cycle, PointBucket = pointBucket, StartsWithBriefVisit = startsWithBriefVisit };

    /// <summary>An abandoned issue: it reached done at <paramref name="closedAt"/>, which is its cycle end, and that is not a delivery.</summary>
    public static IssueCycle OfAbandoned(string issueId, DateTimeOffset closedAt, int reopenCount) =>
        new(issueId, reopenCount) { CycleEnd = closedAt };

    /// <summary>An issue that is not done, or whose history gives no delivery moment.</summary>
    public static IssueCycle OfNotDelivered(string issueId, int reopenCount) => new(issueId, reopenCount);
}

/// <summary>
/// The sprint window of one sprint of the configured board that has started. A null <see cref="End"/> means the sprint
/// is not completed and its window runs to the as-of time. This is the one place that says which sprints count:
/// the metric views read it and never decide for themselves.
/// </summary>
public sealed record DerivedSprintWindow(string SprintId, DateTimeOffset Start, DateTimeOffset? End);

/// <summary>One membership interval of one issue in one sprint. A null <see cref="End"/> means the Sprint field still lists the sprint.</summary>
public sealed record IssueMembershipInterval(string IssueId, string SprintId, DateTimeOffset Start, DateTimeOffset? End);

/// <summary>
/// One issue's time in one status during one sprint (GLOSSARY: Time in status), measured three ways:
/// calendar time, business time and business days. The three are the time as recorded: no brief visit is left
/// out of them, whatever the treatment (GLOSSARY: Treatment), because the team of a sprint and the count of
/// brief visits are taken from the recorded rows (owner decision D93).
/// </summary>
public sealed record SprintStatusTime(string IssueId, string SprintId, string StatusId, TimeSpan CalendarTime, TimeSpan BusinessTime, double BusinessDays)
{
    /// <summary>
    /// The business days the time in status figures are taken from: <see cref="BusinessDays"/>, less the
    /// brief visits the treatment for time in status leaves out (owner decision D84). The same as
    /// <see cref="BusinessDays"/> when nothing is left out, and zero when nothing remains: the issue is then
    /// not in the status's row. Required, with no default, so that code that builds a row without measuring it
    /// does not compile, rather than derive quietly as if the treatment were <c>count</c>.
    /// </summary>
    public required double MeasuredBusinessDays { get; init; }
}

/// <summary>
/// One issue has at least one brief visit to one status that counts toward one sprint (GLOSSARY: Brief visit;
/// <see cref="Intervals.BriefVisits.During"/>). It holds the three IDs and nothing else: no duration, no
/// time, no number of visits.
/// </summary>
public sealed record SprintBriefVisit(string IssueId, string SprintId, string StatusId);

/// <summary>
/// A status the configuration gives a role, with its place in board order (the order the configuration
/// lists the statuses in, from 1), whether its role is done and whether its role is work.
/// </summary>
public sealed record BoardStatus(string StatusId, int Position, bool IsDone, bool IsWork);

/// <summary>The ways an issue's changelog can fail to line up. Each has one fixed message.</summary>
public enum ChangelogAnomalyKind
{
    /// <summary>A status change does not start where the one before it ended, is dated before the issue was created, or the history ends in a status the issue is not in.</summary>
    StatusHistory,

    /// <summary>A Sprint field change does not start from the sprints the one before it left, or the history ends in sprints the field does not list.</summary>
    SprintHistory,

    /// <summary>The issue is in a done-role status, but its status history ends in one that is not done: nothing dates a delivery (owner decision D8).</summary>
    DoneButHistoryEndsOutsideDone,

    /// <summary>The issue is in a done-role status and its history holds no move into one: it was created there (owner decision D9).</summary>
    DoneWithoutMoveIntoDone,
}

/// <summary>
/// One changelog anomaly of one issue. It can only say which issue and which kind: <see cref="Message"/> is the
/// kind's fixed text, so no name, summary or changelog value can travel in it to the store or a log.
/// </summary>
public sealed record IssueAnomaly(string IssueId, ChangelogAnomalyKind Kind)
{
    public string Message => Kind switch
    {
        ChangelogAnomalyKind.StatusHistory => "its status history does not line up",
        ChangelogAnomalyKind.SprintHistory => "its Sprint field history does not line up",
        ChangelogAnomalyKind.DoneButHistoryEndsOutsideDone => "it is in a done status but its status history ends outside done, so it is not counted as delivered",
        ChangelogAnomalyKind.DoneWithoutMoveIntoDone => "it is in a done status but its history holds no move into done, so it is not counted as delivered",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind), Kind, "Not a changelog anomaly kind."),
    };
}

/// <summary>
/// What a rebuild of the derived data was built from, besides its as-of time: a digest that identifies the raw
/// data it read, and every setting a derived value depends on. When any of them no longer matches, the derived
/// data is stale. The settings that decide what was fetched are not here: the store records them with the raw
/// data (<see cref="CollectionScope"/>).
/// </summary>
/// <param name="RawDigest">Identifies the raw data the rebuild read.</param>
/// <param name="TimeZone">The time zone business days were counted in.</param>
/// <param name="Holidays">The holiday list as ISO dates in order, separated by commas.</param>
/// <param name="BaselineSprintIds">The baseline sprint list the baseline views pool over, as a JSON array of the IDs in order, e.g. <c>["41","42"]</c>; <c>[]</c> when there is no baseline.</param>
/// <param name="StatusRoles">Each status and its role in board order, e.g. <c>10001=work,10002=done</c>.</param>
/// <param name="AbandonedResolutionIds">The abandoned resolution IDs in order, separated by commas.</param>
/// <param name="BriefVisitThresholds">The brief visit thresholds (GLOSSARY: Brief visit) as a JSON object of status ID to minutes, the IDs in order, e.g. <c>{"10001":5,"10005":0.5}</c>; <c>{}</c> when no status is checked. The metric view <c>brief_visits_per_sprint</c> reads the listed statuses and their thresholds from the rebuild's record.</param>
/// <param name="PullRequestRepositories">The repositories whose pull requests the rebuild counted, as a JSON object of host to repository names, both in order, e.g. <c>{"github":["owner/name"]}</c>; <see cref="NoPullRequestRepositories"/> when no pull request host is configured. Left out, it is that.</param>
/// <param name="BriefVisitTreatment">The treatment of brief visits (GLOSSARY: Treatment) as a JSON object of each part and its label, the parts in order, e.g. <c>{"cycleTime":"count","timeInStatus":"exclude"}</c>. Left out, it is <see cref="BriefVisitsCounted"/>: a record made without it is of a rebuild that counted brief visits and changed nothing.</param>
/// <param name="FirstCommitEvidence">The first-commit evidence the rebuild was made with (owner decision D117): <see cref="NoFirstCommitEvidence"/> when the setting was left out, and otherwise a JSON object with the issue type IDs left out, in order, e.g. <c>{"excludedIssueTypeIds":["10010"]}</c>. Left out, it is <see cref="NoFirstCommitEvidence"/>.</param>
public sealed record DerivedSource(
    string RawDigest,
    string TimeZone,
    string Holidays,
    string BaselineSprintIds,
    string StatusRoles,
    string AbandonedResolutionIds,
    string BriefVisitThresholds,
    string BriefVisitTreatment = DerivedSource.BriefVisitsCounted,
    string PullRequestRepositories = DerivedSource.NoPullRequestRepositories,
    string FirstCommitEvidence = DerivedSource.NoFirstCommitEvidence)
{
    /// <summary><see cref="FirstCommitEvidence"/> when the setting is left out. The one place that spells it; the metric view reads it from the rebuild's record.</summary>
    public const string NoFirstCommitEvidence = "off";

    /// <summary>Whether the rebuild built the first-commit evidence: the setting was there. A report has the section only then.</summary>
    public bool FirstCommitEvidenceBuilt => FirstCommitEvidence != NoFirstCommitEvidence;

    /// <summary>
    /// How many issue types the rebuild left out of the first-commit evidence (owner decision D117): the
    /// length of the list in <see cref="FirstCommitEvidence"/>, and 0 when the setting was left out. A report
    /// says that types are left out only when this is not 0.
    /// </summary>
    public int IssueTypesLeftOutOfFirstCommitEvidence
    {
        get
        {
            if (!FirstCommitEvidenceBuilt)
            {
                return 0;
            }

            using var evidence = System.Text.Json.JsonDocument.Parse(FirstCommitEvidence);
            return evidence.RootElement.GetProperty(ExcludedIssueTypeIdsName).GetArrayLength();
        }
    }

    /// <summary>The name of the list of issue types in <see cref="FirstCommitEvidence"/>. The one place that spells it.</summary>
    private const string ExcludedIssueTypeIdsName = "excludedIssueTypeIds";

    /// <summary><see cref="FirstCommitEvidence"/> for the setting as derive applies it: the form the store keeps.</summary>
    public static string FirstCommitEvidenceOf(FirstCommitEvidenceSettings? evidence) =>
        evidence is null
            ? NoFirstCommitEvidence
            : System.Text.Json.JsonSerializer.Serialize(new SortedDictionary<string, string[]>(StringComparer.Ordinal) { [ExcludedIssueTypeIdsName] = [.. evidence.ExcludedIssueTypeIds.Order(StringComparer.Ordinal)] });

    /// <summary><see cref="PullRequestRepositories"/> when no pull request host is configured. The one place that spells it.</summary>
    public const string NoPullRequestRepositories = "{}";

    /// <summary>Whether the rebuild counted pull requests at all: a pull request host was configured. A report has its pull request section only then.</summary>
    public bool PullRequestsCounted => PullRequestRepositories != NoPullRequestRepositories;

    /// <summary>The pull request hosts the rebuild counted (<c>PullRequestHosts</c>), in the order <see cref="PullRequestRepositories"/> has them. A report words a host's own rules only for a host that is here.</summary>
    public IReadOnlyList<string> PullRequestHostsCounted
    {
        get
        {
            using var repositories = System.Text.Json.JsonDocument.Parse(PullRequestRepositories);
            return [.. repositories.RootElement.EnumerateObject().Select(host => host.Name)];
        }
    }

    /// <summary>
    /// <see cref="PullRequestRepositories"/> for the configured repositories by host: the form the store keeps,
    /// hosts and repositories in order, e.g. <c>{"github":["owner/name"]}</c>.
    /// </summary>
    public static string PullRequestRepositoriesOf(IReadOnlyDictionary<string, IReadOnlyList<string>> repositoriesByHost)
    {
        var ordered = new SortedDictionary<string, string[]>(StringComparer.Ordinal);
        foreach (var (host, repositories) in repositoriesByHost)
        {
            ordered.Add(host, [.. repositories.Order(StringComparer.Ordinal)]);
        }

        return System.Text.Json.JsonSerializer.Serialize(ordered);
    }

    /// <summary><see cref="BriefVisitThresholds"/> when no status is checked. The one place that spells it.</summary>
    public const string NoBriefVisitThresholds = "{}";

    /// <summary>Whether at least one status is listed in <see cref="BriefVisitThresholds"/>, so that the rebuild looked for brief visits.</summary>
    public bool BriefVisitsChecked => BriefVisitThresholds != NoBriefVisitThresholds;

    /// <summary>
    /// <see cref="BriefVisitThresholds"/> for the thresholds derive applies, by status ID: the form the store
    /// keeps and the view reads, with each threshold in minutes.
    /// </summary>
    public static string BriefVisitThresholdsOf(IReadOnlyDictionary<string, TimeSpan> thresholds)
    {
        if (thresholds.Count == 0)
        {
            return NoBriefVisitThresholds;
        }

        var minutes = new SortedDictionary<string, double>(StringComparer.Ordinal);
        foreach (var (statusId, threshold) in thresholds)
        {
            minutes.Add(statusId, threshold.TotalMinutes);
        }

        return System.Text.Json.JsonSerializer.Serialize(minutes);
    }

    /// <summary><see cref="BriefVisitTreatment"/> when every part is <c>count</c>, which is also what an absent setting means (owner decision D83).</summary>
    public const string BriefVisitsCounted =
        "{\"" + BriefVisitTreatmentSetting.CycleTimeName + "\":\"" + BriefVisitTreatments.Count + "\",\"" + BriefVisitTreatmentSetting.TimeInStatusName + "\":\"" + BriefVisitTreatments.Count + "\"}";

    /// <summary><see cref="BriefVisitTreatment"/> for the treatment derive applies: the form the store keeps.</summary>
    public static string BriefVisitTreatmentOf(BriefVisitTreatmentSetting treatment) =>
        System.Text.Json.JsonSerializer.Serialize(new SortedDictionary<string, string>(StringComparer.Ordinal)
        {
            [BriefVisitTreatmentSetting.CycleTimeName] = BriefVisitTreatments.LabelOf(treatment.CycleTime),
            [BriefVisitTreatmentSetting.TimeInStatusName] = BriefVisitTreatments.LabelOf(treatment.TimeInStatus),
        });

    /// <summary>
    /// Whether the rebuild left brief visits out of time in status: read from <see cref="BriefVisitTreatment"/>,
    /// the record of the treatment derive applied, and never from the configuration.
    /// </summary>
    public bool BriefVisitsLeftOutOfTimeInStatus => LeftOutOf(BriefVisitTreatmentSetting.TimeInStatusName);

    /// <summary>
    /// Whether the rebuild left the cycles that start with a brief visit out of cycle time: read from
    /// <see cref="BriefVisitTreatment"/>, as <see cref="BriefVisitsLeftOutOfTimeInStatus"/> is.
    /// </summary>
    public bool BriefVisitsLeftOutOfCycleTime => LeftOutOf(BriefVisitTreatmentSetting.CycleTimeName);

    /// <summary>
    /// Whether <see cref="BriefVisitTreatment"/> records, for <paramref name="part"/>, a treatment that leaves brief
    /// visits out. A record without the part, or with a label this version does not know, is not read as
    /// <c>count</c>: the derived data is then not this version's to read, and deriving again repairs it.
    /// </summary>
    private bool LeftOutOf(string part)
    {
        using var recorded = System.Text.Json.JsonDocument.Parse(BriefVisitTreatment);
        if (recorded.RootElement.ValueKind != System.Text.Json.JsonValueKind.Object
            || !recorded.RootElement.TryGetProperty(part, out var label)
            || label.ValueKind != System.Text.Json.JsonValueKind.String
            || !BriefVisitTreatments.TryParse(label.GetString(), out var treatment))
        {
            throw new DeriveFirstException("The derived data in the store records a treatment of brief visits this version of the tool does not know.");
        }

        return BriefVisitTreatments.LeavesOut(treatment);
    }

    /// <summary><see cref="BaselineSprintIds"/> for a list of sprint IDs: the form the store keeps and the views read.</summary>
    public static string BaselineSprintIdsOf(IEnumerable<string> sprintIds) =>
        System.Text.Json.JsonSerializer.Serialize(sprintIds.Order(StringComparer.Ordinal));
}

/// <summary>Everything derive computes. It replaces the previous derived data as a whole (ADR-0002).</summary>
public sealed record DerivedData(
    IReadOnlyList<DerivedSprintWindow> SprintWindows,
    IReadOnlyList<IssueStatusInterval> StatusIntervals,
    IReadOnlyList<IssueCycle> IssueCycles,
    IReadOnlyList<IssueMembershipInterval> MembershipIntervals,
    IReadOnlyList<SprintStatusTime> SprintStatusTimes,
    IReadOnlyList<BoardStatus> BoardStatuses)
{
    /// <summary>The as-of time the rebuild used to close open intervals and the running sprint's window.</summary>
    public required DateTimeOffset AsOf { get; init; }

    /// <summary>The changelog anomalies found, at most one per issue and kind.</summary>
    public required IReadOnlyList<IssueAnomaly> Anomalies { get; init; }

    /// <summary>
    /// The IDs of the closed sprints that have no sprint window because Jira gives them neither a completion
    /// time nor a planned end (owner decision D51). They are in no derived table; the run names them.
    /// </summary>
    public IReadOnlyList<string> ClosedSprintsWithoutAnEnd { get; init; } = [];

    /// <summary>The brief visits counted toward a sprint: at most one per issue, sprint and status. Empty when no status is checked.</summary>
    public IReadOnlyList<SprintBriefVisit> BriefVisits { get; init; } = [];

    /// <summary>The waits of the pull requests of the configured repositories: at most one per pull request and measure. Empty when no pull request host is configured.</summary>
    public IReadOnlyList<PullRequestWait> PullRequestWaits { get; init; } = [];

    /// <summary>The measures a pull request can have a wait for, in the order a report lists them.</summary>
    public IReadOnlyList<string> PullRequestMeasures { get; init; } = [];

    /// <summary>The pull requests that had no first code review at a sprint's close: at most one row per sprint and pull request. Empty when no pull request host is configured.</summary>
    public IReadOnlyList<PullRequestWithoutReview> PullRequestsWithoutReview { get; init; } = [];

    /// <summary>What the store holds of each configured pull request host for each measure: one row per host and measure. Empty when no pull request host is configured.</summary>
    public IReadOnlyList<PullRequestHostCoverage> PullRequestCoverage { get; init; } = [];

    /// <summary>The first-commit evidence of each delivered issue that is not of a type left out: one row per issue. Empty when the evidence is off.</summary>
    public IReadOnlyList<FirstCommitIssue> FirstCommitIssues { get; init; } = [];

    /// <summary>The pull requests attributed to those issues, each with what its commit history gives: one row per pull request, selected or not. Empty when the evidence is off.</summary>
    public IReadOnlyList<FirstCommitPullRequest> FirstCommitPullRequests { get; init; } = [];

    /// <summary>What the store holds of each source the evidence is read from: one row per source. Empty when the evidence is off.</summary>
    public IReadOnlyList<FirstCommitSource> FirstCommitSources { get; init; } = [];

    /// <summary>The pull requests that hold a commit Jira lists for one of those issues: one row per issue and pull request. Empty when the evidence is off.</summary>
    public IReadOnlyList<FirstCommitCandidate> FirstCommitCandidates { get; init; } = [];

    /// <summary>The routes by which a pull request names one of those issues: one row per issue and route, attributed or not. Empty when the evidence is off.</summary>
    public IReadOnlyList<FirstCommitIssueRoute> FirstCommitIssueRoutes { get; init; } = [];
}

/// <summary>
/// What the first-commit evidence says of one delivered issue (GLOSSARY: First attributed PR commit; see
/// <c>FirstCommitEvidence</c>). It stands beside the issue's <see cref="IssueCycle"/> and changes nothing in it.
/// </summary>
/// <param name="FirstWorkEntry">
/// The issue's first entry into a work-role status as Jira recorded it: the start of its cycle before any
/// treatment of brief visits. <see cref="IssueCycle.Cycle"/> has no start for a cycle the treatment leaves
/// out, and this is the one place that keeps it then. Null when the issue never entered a work status.
/// </param>
/// <param name="AttributedPullRequests">How many pull requests are attributed to the issue.</param>
/// <param name="OpenedByDelivery">How many of them were opened by the delivery moment; one opened exactly then counts.</param>
/// <param name="FirstCommit">
/// The first commit time: the earliest author time of the pull request opened first among those opened by
/// the delivery, or the one earliest author time of several opened at that same moment when all their
/// histories give the same. Null when the evidence does not give one; <paramref name="Reason"/> then says why.
/// </param>
/// <param name="Reason">One of <see cref="FirstCommitReasons"/> when there is no <paramref name="FirstCommit"/>; null when there is one.</param>
/// <param name="CommitPredatesCreation">The first commit time is before the issue was created. The time is kept as it is.</param>
/// <param name="OffsetDays">
/// The first commit time minus <paramref name="FirstWorkEntry"/>, in elapsed days (divided by 24 hours):
/// negative when the commit is the earlier. Null unless the issue has both, and null when the first commit
/// time is after the delivery (<see cref="CommitAfterDelivery"/>); it is never filled from board time.
/// </param>
public sealed record FirstCommitIssue(
    string IssueId,
    DateTimeOffset? FirstWorkEntry,
    int AttributedPullRequests,
    int OpenedByDelivery,
    DateTimeOffset? FirstCommit,
    string? Reason,
    bool CommitPredatesCreation,
    double? OffsetDays)
{
    /// <summary>
    /// The first commit time is after the issue's delivery moment; at that very moment is not after it. The
    /// time is kept as it is, as evidence, and is compared with nothing: the issue has no <see cref="OffsetDays"/>.
    /// </summary>
    public bool CommitAfterDelivery { get; init; }

    /// <summary>
    /// The moment by which work on the issue is known to have existed, when its first pull request gives no
    /// first commit time (<see cref="Reason"/> is <see cref="FirstCommitReasons.MissingHistory"/> or
    /// <see cref="FirstCommitReasons.UnusableDate"/>): the earliest of the earliest author times
    /// (<see cref="FirstCommitPullRequest.EarliestCommit"/>, which a history gives only when it was read whole
    /// and every commit in it has an author time) of its other pull requests opened by the delivery, when it is
    /// not after the delivery. It is weaker than a first commit time and never stands in for one: it gives no
    /// offset. Null in every other case.
    /// </summary>
    public DateTimeOffset? WorkObservedBy { get; init; }

    /// <summary>How many commits the store holds as listed by Jira among the issue's development links.</summary>
    public int LinkedCommits { get; init; }

    /// <summary>
    /// How many pull requests hold one of those commits in their commit history (<see cref="FirstCommitCandidate"/>):
    /// the candidates. One of them may be a pull request of the issue's; none of them is the issue's for
    /// holding the commit.
    /// </summary>
    public int CandidatePullRequests { get; init; }

    /// <summary>
    /// How many of the candidates are pull requests attributed to the issue by a key or a link
    /// (<see cref="FirstCommitCandidate.Attributed"/>): the commit agrees with that route. Each is counted
    /// once among the issue's pull requests, as before.
    /// </summary>
    public int CorroboratingPullRequests { get; init; }

    /// <summary>One of <see cref="CandidateLookups"/>: what the search for the issue's commits came to. Null when the commits Jira lists for the issue are held as it is now and there are none.</summary>
    public string? CandidateLookup { get; init; }

    /// <summary>
    /// The search was of everything that could hold one of the issue's commits: its commits are held as it
    /// is now, every configured host is held whole with no start date, and every stored history was read
    /// whole. Where it is false and a pull request was found, more pull requests may hold the commit than
    /// were found; where it is false and none was found, that is why the lookup is incomplete.
    /// </summary>
    public bool CandidateSearchWhole { get; init; }

    /// <summary>
    /// The store does not hold the pull requests Jira lists for the issue as the issue is now
    /// (<see cref="RawIssueLinkRead.IsHeldFor"/>): they could not be read for it, or they were not asked
    /// for since it was fetched or last changed. A pull request that only such a link would name is not
    /// among the issue's, so the rows of the sprint the issue was delivered in are read in part, and no
    /// other sprint's (owner decision D138).
    /// </summary>
    public bool LinksNotHeld { get; init; }

    /// <summary>
    /// The same of the commits Jira lists for the issue (<see cref="RawIssueCommitRead.IsHeldFor"/>), which
    /// are read on their own (owner decision D142): only the numbers that rest on those commits are read in
    /// part for it, and only in the rows of the sprint the issue was delivered in.
    /// </summary>
    public bool CommitsNotHeld { get; init; }

    /// <summary>
    /// The pull requests Jira lists for the issue are held only through a read that failed and kept what the
    /// store held, the issue not having changed since (<see cref="LinkReadStates.Kept"/>; owner decisions D154
    /// and D156). The numbers rest on them, but they were not read at the issue's last read: a report does not
    /// say of such an issue that its links were read again then.
    /// </summary>
    public bool LinksKept { get; init; }

    /// <summary>The same of the commits Jira lists for the issue.</summary>
    public bool CommitsKept { get; init; }
}

/// <summary>
/// The values of <see cref="FirstCommitIssue.CandidateLookup"/>: what looking for the commits Jira lists for
/// an issue, in the commit histories the store holds, came to.
/// </summary>
public static class CandidateLookups
{
    /// <summary>
    /// One of the commit histories the store holds has such a commit. That no other pull request holds it
    /// is known only when the search was of everything (<see cref="FirstCommitIssue.CandidateSearchWhole"/>).
    /// </summary>
    public const string SingleCandidate = "single candidate";

    /// <summary>More than one of the commit histories the store holds has such a commit. None is chosen over another, and still more pull requests may hold it unless the search was of everything.</summary>
    public const string MultipleCandidates = "multiple candidates";

    /// <summary>No pull request holds such a commit, and every history that could was read whole: a search that came to its end and found nothing.</summary>
    public const string NoCandidate = "no candidate";

    /// <summary>
    /// No pull request was found, and that does not say none holds such a commit: a pull request's history
    /// could not be read, was not read or cannot be shown to be whole, or the commits Jira lists for the
    /// issue could not be read, so that it is not known which they are.
    /// </summary>
    public const string Incomplete = "incomplete";
}

/// <summary>
/// A pull request that holds, in its commit history, a commit Jira lists among an issue's development links
/// (the spec's "Shared SHA"): a candidate for the issue. One row per issue and pull request, however many
/// such commits the pull request holds. A pull request can be a candidate for several issues.
/// </summary>
/// <param name="Attributed">
/// The pull request is attributed to this issue by a key or a link (<see cref="FirstCommitPullRequest"/>):
/// the shared commit agrees with that. Where it is false the pull request is a candidate only: it is not the
/// issue's, and nothing of it is the issue's evidence.
/// </param>
public sealed record FirstCommitCandidate(string IssueId, string Host, string Repository, long Number, bool Attributed);

/// <summary>
/// A route by which a pull request of a configured repository names a delivered issue (the spec's "Report":
/// distinct issues per route): one row per issue and route, however many pull requests name the issue by it.
/// The issue's key is in a stored pull request's source branch name (<see cref="IssueKeyRoutes.Branch"/>) or
/// in its title (<see cref="IssueKeyRoutes.Title"/>), or Jira lists a pull request of a configured repository
/// among the issue's development links (<see cref="IssueKeyRoutes.JiraLink"/>), whether or not the store
/// holds that pull request. A route that names an issue does not attribute by itself: the pull request may
/// hold another issue's key as well (<see cref="FirstCommitReasons.ConflictingAttribution"/>), or may be one
/// the store does not hold (owner decision D136). So an issue can have a row here and no attributed pull
/// request; an issue with an attributed pull request always has a row. A commit Jira lists is no route: it
/// makes a candidate (<see cref="FirstCommitCandidate"/>).
/// </summary>
/// <param name="Route">One of <see cref="IssueKeyRoutes"/>.</param>
public sealed record FirstCommitIssueRoute(string IssueId, string Route);

/// <summary>
/// The values of <see cref="FirstCommitIssue.Reason"/>: why an issue's evidence stops short of a first commit
/// time. The list is the spec's and is closed; each value is given by the rule that finds its case.
/// </summary>
public static class FirstCommitReasons
{
    /// <summary>No pull request the store holds is attributed to the issue. It does not say the issue involved no code.</summary>
    public const string NoMatch = "no match in readable scope";

    /// <summary>The issue is linked to a pull request outside the configured repositories.</summary>
    public const string OutsideScope = "outside scope";

    /// <summary>
    /// No pull request is attributed to the issue, and a pull request holds a commit Jira lists for it
    /// (<see cref="FirstCommitCandidate"/>): a shared commit alone attributes nothing.
    /// </summary>
    public const string CandidateOnly = "candidate only";

    /// <summary>The routes that name an issue for a pull request disagree, so it is attributed to no issue.</summary>
    public const string ConflictingAttribution = "conflicting attribution";

    /// <summary>Every attributed pull request was opened after the delivery, and none of those can give the first commit time.</summary>
    public const string PostDeliveryOnly = "post-delivery PR only";

    /// <summary>
    /// More than one pull request was opened at the earliest moment, and their histories do not all give the
    /// same earliest author time: one of them is not whole or has no usable date, or they differ. The tie is
    /// never broken by pull request number.
    /// </summary>
    public const string AmbiguousFirstPullRequest = "first PR ambiguous";

    /// <summary>
    /// The commit history of the first pull request was not read, could not be read, or cannot be shown to be
    /// whole. Also when Jira lists for the issue, and for no other, a pull request that the store does not
    /// hold: it may be the first, and nothing of it is known (owner decisions D136 and D149).
    /// </summary>
    public const string MissingHistory = "missing history";

    /// <summary>The commit history of the first pull request was read and gives no earliest author time: it lists no commit, or one without an author time.</summary>
    public const string UnusableDate = "unusable date";
}

/// <summary>The values of <c>population</c> in the metric view <c>first_commit_evidence_per_sprint</c>: which delivered issues a row is of.</summary>
public static class FirstCommitPopulations
{
    /// <summary>Every delivered issue whose type the setting does not leave out.</summary>
    public const string Delivered = "delivered";

    /// <summary>Those of them whose cycle starts with a brief visit, whatever the treatment for cycle time.</summary>
    public const string BriefStart = "brief start";
}

/// <summary>
/// One pull request attributed to a delivered issue, with what it gives as evidence. Every attributed pull
/// request has a row, whatever became of it: merged, closed without a merge, still open, opened after the
/// delivery. Exactly one of an issue's rows is <paramref name="Selected"/> when the issue has a first pull
/// request, and every row of those tied on the earliest opening when their histories agree.
/// </summary>
/// <param name="OpenedAfterDelivery">It was opened after the issue's delivery moment: it is kept as evidence and never selected.</param>
/// <param name="Commits">One of <see cref="PullRequestCommitStates"/>: what the store holds of its commit history.</param>
/// <param name="EarliestCommit">The earliest author time of its commits; null unless the history was read whole and every commit has one.</param>
/// <param name="Selected">
/// It is the issue's first pull request: the one opened first among those opened by the delivery, or one of
/// several opened at that same moment whose histories all give the same earliest author time.
/// </param>
public sealed record FirstCommitPullRequest(
    string Host,
    string Repository,
    long Number,
    string IssueId,
    DateTimeOffset Opened,
    bool OpenedAfterDelivery,
    string Commits,
    DateTimeOffset? EarliestCommit,
    bool Selected)
{
    /// <summary>The routes that name the issue for the pull request. Several routes to one pull request agree about it: it is one pull request.</summary>
    public PullRequestRoutes Routes { get; init; } = new(KeyInBranch: false, KeyInTitle: false, JiraLink: false);
}

/// <summary>
/// By which routes an attributed pull request names its issue (<see cref="IssueKeyRoutes"/>): at least one of
/// them, and every one that does names the same issue.
/// </summary>
/// <param name="KeyInBranch">The issue's key is in the pull request's source branch name.</param>
/// <param name="KeyInTitle">The issue's key is in the pull request's title.</param>
/// <param name="JiraLink">The issue's development links in Jira name the pull request.</param>
public sealed record PullRequestRoutes(bool KeyInBranch, bool KeyInTitle, bool JiraLink);

/// <summary>
/// What the store holds of one source the first-commit evidence is read from. Only when every source is
/// <see cref="PullRequestCoverageStates.Read"/> is an issue without a match an issue the sources were searched for.
/// </summary>
/// <param name="Source">The source: a pull request host (<see cref="PullRequestHosts"/>), or one of <see cref="FirstCommitSources"/>.</param>
/// <param name="Position">The source's place among the sources, from 1.</param>
/// <param name="State">
/// One of <see cref="PullRequestCoverageStates.Read"/>, <see cref="PullRequestCoverageStates.FailedRead"/>,
/// <see cref="PullRequestCoverageStates.NotRead"/> and <see cref="PullRequestCoverageStates.Partial"/>.
/// </param>
/// <param name="CollectFrom">The start date the host's stored pull requests were collected under, or null (<see cref="RawPullRequestHost.CollectFrom"/>).</param>
public sealed record FirstCommitSource(string Source, long Position, string State, DateTimeOffset? CollectFrom);

/// <summary>The values of <see cref="FirstCommitSource.Source"/> that are not a pull request host.</summary>
public static class FirstCommitSources
{
    /// <summary>The pull requests Jira lists among each issue's development links (owner decision D121).</summary>
    public const string JiraDevelopmentLinks = "jira development links";

    /// <summary>
    /// The commits Jira lists among each issue's development links: a source of its own, read beside the
    /// pull request links and judged apart from them (owner decision D142). Only the numbers of what the
    /// search for those commits came to rest on it; which pull requests are an issue's does not.
    /// </summary>
    public const string JiraCommitLinks = "jira commit links";
}

/// <summary>
/// The values of <c>state</c> in the metric view <c>first_commit_source_per_sprint</c>: what one sprint's
/// rows rest on of a source of the first-commit evidence. For a host they are <see cref="FirstCommitSource.State"/>'s
/// four, and a host that was read is <see cref="FromAStartDate"/> for a sprint its start date counts
/// against (owner decision D124). What Jira lists is <see cref="PullRequestCoverageStates.Read"/> for a sprint
/// whose issues it is all held for and <see cref="PullRequestCoverageStates.Partial"/> for the sprint in which
/// an issue it is not held for was delivered, whatever became of its last read (owner decision D138).
/// </summary>
public static class FirstCommitSourceStates
{
    /// <summary>
    /// A host that was read, whose pull requests are collected from a start date, for a sprint that began
    /// before that date and for the issues delivered between sprints: a pull request last active before the
    /// date is not in the store.
    /// </summary>
    public const string FromAStartDate = "from a start date";
}

/// <summary>
/// What the store holds of one configured pull request host for one measure (see <c>PullRequestTiming.Coverage</c>).
/// </summary>
/// <param name="Host">One of <see cref="PullRequestHosts"/>.</param>
/// <param name="Position">The host's place among the configured hosts, from 1.</param>
/// <param name="Measure">One of <c>PullRequestTiming.Measures</c>.</param>
/// <param name="Coverage">One of <see cref="PullRequestCoverageStates"/>.</param>
/// <param name="CollectFrom">
/// The start date the host's stored pull requests were collected under (<see cref="RawPullRequestHost.CollectFrom"/>),
/// or null when none bounded them. The views mark a host's rows of a sprint that began before it as
/// <see cref="PullRequestCoverageStates.Partial"/> when the host is otherwise <see cref="PullRequestCoverageStates.Read"/>.
/// </param>
public sealed record PullRequestHostCoverage(string Host, long Position, string Measure, string Coverage, DateTimeOffset? CollectFrom = null);

/// <summary>
/// The values of <see cref="PullRequestHostCoverage.Coverage"/>, and those of a combined row of the view
/// <c>pr_timing_per_sprint</c>. Only under <see cref="Read"/> (and, combined, <see cref="Complete"/>) is the
/// absence of a wait a count of zero; under every other value it is not known.
/// </summary>
public static class PullRequestCoverageStates
{
    /// <summary>The host's last collection ended and what the measure rests on was read, however little there was.</summary>
    public const string Read = "read";

    /// <summary>
    /// The host's last collection failed: what the store holds of it is what earlier collections read, and what
    /// the failed one had read whole when it stopped part-way. It may be short of what the host has now.
    /// </summary>
    public const string FailedRead = "failed read";

    /// <summary>The host is configured and no collection of it has ended or failed yet.</summary>
    public const string NotRead = "not read";

    /// <summary>The host was read, and the reviews the measure rests on were not: the measure has no wait from it.</summary>
    public const string ReviewsNotRead = "reviews not read";

    /// <summary>
    /// The host's last collection ended, and a repository that is configured now was not one it went through:
    /// it was added to the configuration since. The host's rows hold the other repositories' pull requests
    /// only, and the next collection reads the one that is missing.
    /// </summary>
    public const string RepositoryNotRead = "repository not read";

    /// <summary>A combined row for which every configured host is <see cref="Read"/>.</summary>
    public const string Complete = "complete";

    /// <summary>
    /// A row that holds only part of what its hosts have. A combined row for which at least one configured
    /// host is not <see cref="Read"/>. Also a host's own row of a sprint that began before the start date the
    /// host's pull requests were collected under (<see cref="PullRequestHostCoverage.CollectFrom"/>), and its
    /// row of the waits in no sprint when there is such a date: the host was read, and pull requests last
    /// active before the date are not in the store. The views give this value; derive records the date.
    /// </summary>
    public const string Partial = "partial";

    /// <summary>The host scope of the rows that hold every configured host's waits together.</summary>
    public const string CombinedScope = "combined";
}

/// <summary>
/// One pull request that had no first code review when a sprint closed, or at the as-of time for a sprint
/// still running (see <c>PullRequestsWithoutReview</c>). It is an explanation and no wait: it has no duration.
/// It carries no author: pull request results are not grouped or counted by person.
/// </summary>
/// <param name="State">One of <c>PullRequestReviewStates</c>: why it has none.</param>
/// <param name="Activity">One of <c>PullRequestReviewActivities</c>: what had been submitted on it by then.</param>
public sealed record PullRequestWithoutReview(string SprintId, string Host, string Repository, long Number, string State, string Activity);

/// <summary>
/// One wait of one pull request: from its opening to the event that ended the wait for <see cref="Measure"/>
/// (see <c>PullRequestTiming</c>). <see cref="SprintId"/> is the sprint whose window holds <see cref="Ended"/>;
/// null when no window or more than one holds it. <see cref="ElapsedDays"/> is the whole wait divided by 24
/// hours, and <see cref="BusinessDays"/> the same wait in business days; neither is clipped to a sprint.
/// It carries no author: pull request figures are not grouped or counted by person.
/// </summary>
public sealed record PullRequestWait(
    string Host,
    string Repository,
    long Number,
    string Measure,
    DateTimeOffset Opened,
    DateTimeOffset Ended,
    double ElapsedDays,
    double BusinessDays,
    string? SprintId);
