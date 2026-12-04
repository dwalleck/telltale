namespace Telltale.Pipeline.Tests.Harness;

/// <summary>
/// The metric views: what <c>query</c> may read. The one list for every test that speaks of all of them. A view
/// added later is added here. No view has a column that says a figure was withheld: none is (ADR-0009;
/// <c>NothingIsWithheldTests</c>).
/// </summary>
public static class MetricViews
{
    /// <summary>
    /// Every metric view's name. The order here does not matter: a test that needs the order <c>query</c> names
    /// them in sorts them as it does, ordinally.
    /// </summary>
    public static readonly IReadOnlyList<string> All =
    [
        "baseline_cycle_time_all_buckets",
        "baseline_cycle_time_per_bucket",
        "baseline_sprint",
        "baseline_time_in_status",
        "board_work_status",
        "brief_visit_treatment",
        "brief_visits_per_sprint",
        "cycle_starts_with_brief_visit_per_sprint",
        "cycle_time_all_buckets_per_sprint",
        "cycle_time_per_sprint_and_bucket",
        "data_quality",
        "delivered_per_sprint",
        "first_commit_evidence_per_sprint",
        "first_commit_source_per_sprint",
        "pr_timing_per_sprint",
        "pr_without_review_per_sprint",
        "time_in_status_per_sprint",
    ];

    /// <summary>
    /// The metric views of the first-commit evidence: they have rows only with the <c>firstCommitEvidence</c>
    /// setting, so a test that compares a store with the setting against one without leaves them out.
    /// </summary>
    public static readonly IReadOnlyList<string> OfTheFirstCommitEvidence = ["first_commit_evidence_per_sprint", "first_commit_source_per_sprint"];
}
