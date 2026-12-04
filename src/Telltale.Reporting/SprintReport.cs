using System.Data.Common;
using System.Globalization;
using System.Text;
using Telltale.Core;
using Telltale.Core.Derive;
using Telltale.Core.Storage;

namespace Telltale.Reporting;

/// <summary>
/// The markdown report for one sprint. It reads metric views only, so it holds no issue keys, no names and
/// nothing grouped by person. No figure is withheld for the number of people behind it (ADR-0009).
/// </summary>
public static class SprintReport
{
    /// <summary>What a baseline cell says when the baseline sprints have no issue in the row's bucket or status.</summary>
    private const string NoBaseline = "none";

    /// <summary>The report's file name for a sprint: reports are named by sprint ID.</summary>
    public static string FileName(string sprintId) => $"sprint-{sprintId}.md";

    /// <summary>
    /// The ID of the sprint that completed last, or null when none has. When a sprint ended is its
    /// sprint window's end, which derive decides.
    /// </summary>
    public static async Task<string?> MostRecentlyCompletedSprintAsync(ITelltaleStore store, CancellationToken cancellationToken = default)
    {
        var sprints = await store.QueryViewsAsync<string>(
            "SELECT sprint_id FROM delivered_per_sprint WHERE state = @closed ORDER BY ended DESC, started DESC, sprint_id DESC LIMIT 1;",
            new { closed = SprintStates.Closed },
            cancellationToken);

        return sprints is [var sprintId] ? sprintId : null;
    }

    /// <summary>
    /// Renders the report. Dates are shown in <paramref name="teamTimeZone"/>. <paramref name="baselineSprintIds"/>
    /// is the baseline sprint list the derived data was built with, in order: when it is not empty, both tables
    /// get baseline columns and the method note says what the baseline is. <paramref name="derivedFrom"/> is
    /// the record of the derived data the report is written from, which the caller reads once from the store
    /// (<see cref="ITelltaleStore.ReadDerivedSourceAsync"/>). The report takes from it, as the metric views do,
    /// whether a status was listed under
    /// <c>briefVisitThresholds</c> (<see cref="DerivedSource.BriefVisitsChecked"/>). With a status listed the
    /// method note explains the footer's brief visit lines, also for a sprint that has none, and the footer
    /// ends with its cycle time line when a listed status has the work role, which the note then explains
    /// too. With no status listed the report is what it was before brief visits were counted, and neither
    /// brief visit view is read.
    /// It also takes the treatment of brief visits the rebuild applied (GLOSSARY: Treatment;
    /// <see cref="DerivedSource.BriefVisitsLeftOutOfTimeInStatus"/>): when brief visits were left out of time in
    /// status, the report says so under its heading, marks the row of every listed status, and words the method
    /// note's paragraph on brief visits accordingly. While both metrics count them, the report is what it was
    /// before a treatment could be chosen, plus the note's sentences on the footer's cycle time line when the
    /// footer has it. When the cycles that start with a brief visit were left out of cycle time
    /// (<see cref="DerivedSource.BriefVisitsLeftOutOfCycleTime"/>), the report says so under its heading, puts
    /// one note under the cycle time table whatever the table holds, says in the footer's cycle time line that
    /// the issues have no cycle time, and words the method note accordingly.
    /// </summary>
    public static async Task<string> RenderAsync(ITelltaleStore store, string sprintId, TimeZoneInfo teamTimeZone, IReadOnlyList<string> baselineSprintIds, DerivedSource derivedFrom, CancellationToken cancellationToken = default)
    {
        var briefVisitsChecked = derivedFrom.BriefVisitsChecked;

        // The treatment in force is the one the rebuild recorded. Leaving out acts on the listed statuses only,
        // and which rows those are is the brief visit view's to say (ReadTimeInStatusAsync).
        var leftOutOfTimeInStatus = derivedFrom.BriefVisitsLeftOutOfTimeInStatus;
        var leftOutOfCycleTime = derivedFrom.BriefVisitsLeftOutOfCycleTime;

        var hasBaseline = baselineSprintIds.Count > 0;
        var rows = await store.QueryViewsAsync<DeliveredRow>(
            "SELECT sprint_name, started, ended, planned_end, delivered_count FROM delivered_per_sprint WHERE sprint_id = @sprintId;",
            new { sprintId },
            cancellationToken);

        if (rows is not [var sprint])
        {
            throw new UserFacingException($"Sprint {sprintId} is not in the store, or has not started. Check the ID against the board's sprints.");
        }

        // Each section is one block of the report, in order. A new section is a new method and a line here.
        var report = new StringBuilder();
        AppendTitle(report, sprint, teamTimeZone);
        AppendBriefVisitsLeftOut(report, leftOutOfTimeInStatus, leftOutOfCycleTime);
        AppendDeliveredCount(report, sprint);
        AppendCycleTime(report, hasBaseline, leftOutOfCycleTime, await store.QueryViewsAsync<CycleTimeRow>(
            """
            SELECT v.point_bucket, v.issue_count, v.median_business_days, v.p85_business_days, v.median_calendar_days, v.p85_calendar_days,
                   b.median_business_days AS baseline_median_business_days, b.p85_business_days AS baseline_p85_business_days
            FROM cycle_time_per_sprint_and_bucket v
            LEFT JOIN baseline_cycle_time_per_bucket b ON b.point_bucket IS v.point_bucket
            WHERE v.sprint_id = @sprintId
            ORDER BY v.point_bucket IS NULL, v.point_bucket;
            """,
            new { sprintId },
            cancellationToken));
        AppendTimeInStatus(report, hasBaseline, await ReadTimeInStatusAsync(store, sprintId, leftOutOfTimeInStatus, cancellationToken), leftOutOfTimeInStatus);

        // The pull request section is there only when the rebuild counted pull requests: without a pull
        // request host configured the view has no rows and is not asked, and the report is what it was.
        if (derivedFrom.PullRequestsCounted)
        {
            AppendPullRequestTiming(report, await store.QueryViewsAsync<PullRequestTimingRow>(
                "SELECT measure, sprint_id IS NULL AS in_no_sprint, host_scope, coverage, sample_count, median_elapsed_days, p85_elapsed_days, median_business_days, p85_business_days FROM pr_timing_per_sprint WHERE sprint_id = @sprintId OR sprint_id IS NULL ORDER BY measure_position, host_scope_position;",
                new { sprintId },
                cancellationToken), derivedFrom.PullRequestHostsCounted);
            AppendPullRequestsWithoutReview(report, await store.QueryViewsAsync<PullRequestsWithoutReviewRow>(
                "SELECT host_scope, coverage, waiting, closed_without_review, no_activity, automation_only, ops_only, unclassifiable, history_not_read FROM pr_without_review_per_sprint WHERE sprint_id = @sprintId ORDER BY host_scope_position;",
                new { sprintId },
                cancellationToken), derivedFrom.PullRequestHostsCounted);
        }

        // The first-commit section follows the pull request tables (owner decision D125). It is there only
        // when the rebuild built the evidence: without the setting the view has no rows and is not asked,
        // and the report is what it was.
        if (derivedFrom.FirstCommitEvidenceBuilt)
        {
            var sources = await store.QueryViewsAsync<FirstCommitSourceRow>(
                "SELECT sprint_id IS NULL AS in_no_sprint, source, state, source_state, kept_issue_count FROM first_commit_source_per_sprint WHERE sprint_id = @sprintId OR sprint_id IS NULL ORDER BY source_position, sprint_id IS NULL;",
                new { sprintId },
                cancellationToken);

            // Whether a sprint of the board was active when Jira was last read: the store holds the state each
            // sprint had then, and the read of Jira's development links that followed asked about every issue
            // of such a sprint (owner decision D159).
            var aSprintIsActive = (await store.QueryViewsAsync<string>(
                "SELECT sprint_id FROM delivered_per_sprint WHERE state = @active LIMIT 1;",
                new { active = SprintStates.Active },
                cancellationToken)).Count > 0;
            AppendFirstCommitEvidence(report, await store.QueryViewsAsync<FirstCommitEvidenceRow>(
                "SELECT sprint_id IS NULL AS in_no_sprint, population, coverage, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count, commit_predates_creation_issue_count, commit_after_delivery_issue_count, work_observed_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count, commit_link_coverage, single_candidate_issue_count, multiple_candidates_issue_count, no_candidate_issue_count, candidate_lookup_incomplete_issue_count, candidate_corroborates_issue_count, more_candidates_possible_issue_count, "
                + "no_first_commit_issue_count, no_match_issue_count, no_match_search_incomplete_issue_count, outside_scope_issue_count, candidate_only_issue_count, conflicting_attribution_issue_count, post_delivery_only_issue_count, ambiguous_first_pr_issue_count, missing_history_issue_count, unusable_date_issue_count, commits_could_change_reason_issue_count, "
                + "key_in_branch_issue_count, key_in_title_issue_count, jira_link_issue_count, any_route_issue_count "
                + "FROM first_commit_evidence_per_sprint WHERE sprint_id = @sprintId OR sprint_id IS NULL ORDER BY sprint_id IS NULL, population_position;",
                new { sprintId },
                cancellationToken), sources, derivedFrom.IssueTypesLeftOutOfFirstCommitEvidence, aSprintIsActive);
        }

        var quality = await ReadDataQualityAsync(store, cancellationToken);

        // With no status listed neither brief visit view has rows, so neither is asked. The footer's cycle time
        // line is read before the method note is written, because the note explains the line only when the
        // footer has it: the view has a row for the sprint only when a listed status has the work role.
        IReadOnlyList<CycleStartsRow> cycleStarts = briefVisitsChecked
            ? await store.QueryViewsAsync<CycleStartsRow>(
                "SELECT issue_count FROM cycle_starts_with_brief_visit_per_sprint WHERE sprint_id = @sprintId;",
                new { sprintId },
                cancellationToken)
            : [];
        var briefVisits = new BriefVisitsInTheReport(briefVisitsChecked, leftOutOfTimeInStatus, leftOutOfCycleTime, HasCycleTimeLine: cycleStarts.Count > 0);
        AppendMethodNote(report, quality, briefVisits, baselineSprintIds);
        AppendFooter(report, quality);

        if (briefVisitsChecked)
        {
            // The number of issues left out of a row is asked for only when brief visits were left out: while
            // they are counted the view has none, and the lines are what they were.
            AppendBriefVisits(report, leftOutOfTimeInStatus, await store.QueryViewsAsync<BriefVisitsRow>(
                leftOutOfTimeInStatus
                    ? "SELECT status_name, threshold_minutes, brief_visit_issue_count, left_out_issue_count FROM brief_visits_per_sprint WHERE sprint_id = @sprintId ORDER BY board_position;"
                    : "SELECT status_name, threshold_minutes, brief_visit_issue_count FROM brief_visits_per_sprint WHERE sprint_id = @sprintId ORDER BY board_position;",
                new { sprintId },
                cancellationToken));
            AppendCyclesThatStartWithBriefVisit(report, leftOutOfCycleTime, cycleStarts);
        }

        return report.ToString();
    }

    /// <summary>
    /// The rows of the sprint's time in status table. With <paramref name="leftOutOfTimeInStatus"/> a row
    /// says whether it is adjusted: whether its status is one listed for brief visits. That is read from
    /// <c>brief_visits_per_sprint</c>, which has a row for every listed status that has a row in the table,
    /// and is not worked out here from the recorded thresholds: the mark on a row points to the status's
    /// footer line, and the line is written from the same view, so a marked row always has one. While brief
    /// visits are counted no row is adjusted and that view is not read.
    /// </summary>
    private static Task<IReadOnlyList<TimeInStatusRow>> ReadTimeInStatusAsync(ITelltaleStore store, string sprintId, bool leftOutOfTimeInStatus, CancellationToken cancellationToken) =>
        store.QueryViewsAsync<TimeInStatusRow>(
            $"""
            SELECT v.status_name, v.issue_count, v.median_business_days, v.total_business_days,
                   b.median_business_days AS baseline_median_business_days,
                   {(leftOutOfTimeInStatus ? "l.status_id IS NOT NULL" : "0")} AS adjusted
            FROM time_in_status_per_sprint v
            LEFT JOIN baseline_time_in_status b ON b.status_id = v.status_id
            {(leftOutOfTimeInStatus ? "LEFT JOIN brief_visits_per_sprint l ON l.sprint_id = v.sprint_id AND l.status_id = v.status_id" : "")}
            WHERE v.sprint_id = @sprintId
            ORDER BY v.board_position;
            """,
            new { sprintId },
            cancellationToken);

    // A store without this view never gets here: the view-query path refuses derived data another version
    // of the tool built, or a set of views that is not complete (SqliteStore.QueryViewsAsync).
    private static async Task<DataQualityRow> ReadDataQualityAsync(ITelltaleStore store, CancellationToken cancellationToken) =>
        (await store.QueryViewsAsync<DataQualityRow>("SELECT as_of, time_zone, anomaly_issue_count, delivered_between_sprints_count FROM data_quality;", cancellationToken: cancellationToken)).Single();

    /// <summary>
    /// Renders the report and writes it into <paramref name="directory"/>, and beside it the sprint's summary
    /// (<see cref="SprintSummary"/>; owner decision D164). Returns the two files' paths. The report is rendered
    /// first, so that its refusals are the ones given, and both are rendered before either is written: a
    /// refusal leaves no file, and its words "no report was written" hold for both.
    /// </summary>
    public static async Task<(string Report, string Summary)> WriteAsync(ITelltaleStore store, string sprintId, TimeZoneInfo teamTimeZone, IReadOnlyList<string> baselineSprintIds, DerivedSource derivedFrom, string directory, CancellationToken cancellationToken = default)
    {
        var text = await RenderAsync(store, sprintId, teamTimeZone, baselineSprintIds, derivedFrom, cancellationToken);
        var summary = await SprintSummary.RenderAsync(store, sprintId, withBaseline: baselineSprintIds.Count > 0, cancellationToken);

        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName(sprintId));
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
        var summaryPath = Path.Combine(directory, SprintSummary.FileName(sprintId));
        await File.WriteAllTextAsync(summaryPath, summary, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false), cancellationToken);
        return (path, summaryPath);
    }

    private static void AppendTitle(StringBuilder report, DeliveredRow sprint, TimeZoneInfo teamTimeZone)
    {
        // The dates are the sprint window's, which the figures were counted in. A sprint that is not
        // completed has no end yet: its window runs to the as-of time. Its planned end is shown as a plan,
        // in words that stay true once that day has passed.
        var start = LocalDate(sprint.Started, teamTimeZone);
        var dates = sprint.Ended is not null ? $"{start} to {LocalDate(sprint.Ended, teamTimeZone)}"
            : sprint.PlannedEnd is null ? $"from {start}, still running"
            : $"from {start}, still running; planned end {LocalDate(sprint.PlannedEnd, teamTimeZone)}";

        report.Append("# ").Append(Markdown.Text(sprint.SprintName)).Append(" (").Append(dates).Append(")\n\n");
    }

    /// <summary>
    /// The line under the heading of a report whose figures were adjusted by a treatment of brief visits
    /// (GLOSSARY: Treatment; owner decision D86), so that a reader knows before reading a number. It names each metric that was adjusted, time in status,
    /// cycle time or both, and says of each what was done: what the mark on a time in status row means
    /// (<see cref="AdjustedMark"/>), and that a delivered issue whose cycle starts with a brief visit has no
    /// cycle time (D85). A report under <c>count</c> for both has no such line. The line is there whether or
    /// not anything was left out in this sprint.
    /// </summary>
    private static void AppendBriefVisitsLeftOut(StringBuilder report, bool leftOutOfTimeInStatus, bool leftOutOfCycleTime)
    {
        if (!leftOutOfTimeInStatus && !leftOutOfCycleTime)
        {
            return;
        }

        var both = leftOutOfTimeInStatus && leftOutOfCycleTime;
        report.Append("Brief visits are left out of ")
            .Append(both ? "time in status and of cycle time" : leftOutOfTimeInStatus ? "time in status" : "cycle time")
            .Append(" in this report.");
        if (leftOutOfTimeInStatus)
        {
            report.Append(" A row of ").Append(both ? "the time in status table" : "that table")
                .Append(" marked \"adjusted\" is of a status listed for brief visits: its figures are of what remains, and the footer gives the number of its issues that had a brief visit and the number left out of the row.");
        }

        if (leftOutOfCycleTime)
        {
            report.Append(" A delivered issue whose cycle starts with a brief visit has no cycle time: the cycle time table's figures are of the cycles that remain, and the footer gives the number of such issues.");
        }

        report.Append("\n\n");
    }

    /// <summary>
    /// The note under the cycle time table of a report whose cycles that start with a brief visit were left
    /// out (owner decisions D86 and D101). It points to the footer, where the number of those issues is. It
    /// is there whatever the table holds, also when the table says no issue has a cycle time.
    /// </summary>
    private const string CycleTimeNote = "\nA delivered issue whose cycle starts with a brief visit has no cycle time and is not in this table (adjusted: see the footer).\n";

    /// <summary>
    /// The mark on the time in status row of a status whose brief visits are left out (owner decision D86). It
    /// points to the footer, where the status's brief visit line is. Every listed status's row carries it,
    /// whether or not anything was left out of the row in this sprint.
    /// </summary>
    private const string AdjustedMark = " (adjusted: see the footer)";

    private static void AppendDeliveredCount(StringBuilder report, DeliveredRow sprint) =>
        report.Append("Delivered issues: ").Append(Count(sprint.DeliveredCount, "delivered_per_sprint")).Append('\n');

    /// <summary>
    /// The cycle time section: its heading, the table (<see cref="AppendCycleTimeTable"/>) and, with
    /// <paramref name="leftOutOfCycleTime"/>, <see cref="CycleTimeNote"/> under it, whatever the table holds.
    /// </summary>
    private static void AppendCycleTime(StringBuilder report, bool hasBaseline, bool leftOutOfCycleTime, IReadOnlyList<CycleTimeRow> buckets)
    {
        report.Append("\n## Cycle time by point bucket\n\n");
        AppendCycleTimeTable(report, hasBaseline, buckets);
        if (leftOutOfCycleTime)
        {
            report.Append(CycleTimeNote);
        }
    }

    /// <summary>The cycle time table: one row per point bucket, smallest estimate first and unestimated issues last.</summary>
    private static void AppendCycleTimeTable(StringBuilder report, bool hasBaseline, IReadOnlyList<CycleTimeRow> buckets)
    {
        if (buckets.Count == 0)
        {
            report.Append("No issue delivered in this sprint has a cycle time.\n");
            return;
        }

        string[] baselineHead = hasBaseline ? ["Baseline median (business days)", "Baseline P85 (business days)"] : [];
        AppendTableHead(report, ["Point bucket", "Issues with a cycle time", "Median (business days)", "P85 (business days)", "Median (calendar days)", "P85 (calendar days)", .. baselineHead]);
        foreach (var bucket in buckets)
        {
            string[] baselineCells = hasBaseline ? [BaselineDays(bucket.BaselineMedianBusinessDays), BaselineDays(bucket.BaselineP85BusinessDays)] : [];
            const string View = "cycle_time_per_sprint_and_bucket";
            AppendTableRow(report, [BucketLabel(bucket.PointBucket), Count(bucket.IssueCount, View), Days(bucket.MedianBusinessDays, View), Days(bucket.P85BusinessDays, View), Days(bucket.MedianCalendarDays, View), Days(bucket.P85CalendarDays, View), .. baselineCells]);
        }
    }

    /// <summary>
    /// One row per status issues spent time in during the sprint, in board order. A status nobody was in has no row.
    /// A row that is adjusted (<see cref="ReadTimeInStatusAsync"/>) carries <see cref="AdjustedMark"/> after its name.
    /// A table with no row says so in a sentence, worded by <paramref name="leftOutOfTimeInStatus"/>.
    /// </summary>
    private static void AppendTimeInStatus(StringBuilder report, bool hasBaseline, IReadOnlyList<TimeInStatusRow> rows, bool leftOutOfTimeInStatus)
    {
        report.Append("\n## Time in status\n\n");
        if (rows.Count == 0)
        {
            // With brief visits left out the table can have no row because every issue was left out of every
            // row, and the footer then says how many: "no issue spent time" would be untrue. The sentence is
            // the same whether or not anything was left out, as the mark on a row is.
            report.Append(leftOutOfTimeInStatus
                ? "No issue of this sprint has time in a status that is not done once brief visits are left out (adjusted: see the footer).\n"
                : "No issue of this sprint spent time in a status that is not done.\n");
            return;
        }

        string[] baselineHead = hasBaseline ? ["Baseline median (business days)"] : [];
        AppendTableHead(report, ["Status", "Issues", "Median (business days)", "Total (business days)", .. baselineHead]);
        foreach (var row in rows)
        {
            string[] baselineCells = hasBaseline ? [BaselineDays(row.BaselineMedianBusinessDays)] : [];
            var status = row.Adjusted != 0 ? row.StatusName + AdjustedMark : row.StatusName;
            const string View = "time_in_status_per_sprint";
            AppendTableRow(report, [status, Count(row.IssueCount, View), Days(row.MedianBusinessDays, View), Days(row.TotalBusinessDays, View), .. baselineCells]);
        }
    }

    /// <summary>
    /// How the pull request table names each measure of <c>pr_timing_per_sprint</c>. A measure the view gains
    /// is given its words here; one without an entry is printed under its own name, never left out.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> PullRequestMeasureLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [PullRequestTiming.FirstCodeReview] = "First code review",
        [PullRequestTiming.FirstCodeApproval] = "First code approval",
        [PullRequestTiming.Merge] = "Merge",
    };

    /// <summary>
    /// The pull request section's note on Azure DevOps's own rules, written when that host is counted.
    /// </summary>
    private const string AzureDevOpsExplained =
        "- On Azure DevOps, a first code review is the first vote other than a reset, or the first text comment on a file, by someone other than the author, made before the pull request closed. "
        + "A first code approval is the first such vote in favour: approved, or approved with suggestions. A merge is a completion: an abandoned pull request has none, and keeps the reviews it got before it was closed. "
        + "A vote is timed by the record of the vote itself and counted for the reviewer who cast it; a reviewer's current vote has no time and is not used. "
        + "Comments on the pull request as a whole, the author's own comments and votes, and everything from the accounts configured as automation are not code reviews. No Ops group is set apart on Azure DevOps. "
        + "Which accounts are automation is read from the configuration when a comment or vote is first collected, and it keeps that class.\n";

    /// <summary>What a figure's cell says when no pull request has a wait for the row's measure in the sprint: there is no figure.</summary>
    private const string NoWait = "none";

    /// <summary>
    /// The pull request section: one row for each measure the view gives for the sprint, in the view's order,
    /// with the number of pull requests and the median and P85 of their waits on each clock; then the number of
    /// waits the view keeps in no sprint, when there are any; then what the figures are of
    /// (<see cref="AppendPullRequestTimingExplained"/>). It is written only when the derived
    /// data was built with a pull request host configured; a report without one is what it was before.
    /// </summary>
    private static void AppendPullRequestTiming(StringBuilder report, IReadOnlyList<PullRequestTimingRow> rows, IReadOnlyList<string> hosts)
    {
        report.Append("\n## Pull request timing\n\n");

        // The view has combined rows only when more than one host is configured, and only then does the table
        // say whose pull requests a row is of: with one host every row is that host's.
        var severalHosts = rows.Any(row => row.HostScope == PullRequestCoverageStates.CombinedScope);
        if (severalHosts)
        {
            AppendTableRow(report, "Wait from opening to", "Host", "Pull requests", "Median (elapsed days)", "P85 (elapsed days)", "Median (business days)", "P85 (business days)");
            report.Append("| --- | --- | ---: | ---: | ---: | ---: | ---: |\n");
        }
        else
        {
            AppendTableHead(report, "Wait from opening to", "Pull requests", "Median (elapsed days)", "P85 (elapsed days)", "Median (business days)", "P85 (business days)");
        }

        // A host's row of a wait whose reviews were not read is not in the table: the line under it names it.
        foreach (var row in rows.Where(row => row.InNoSprint == 0 && row.Coverage != PullRequestCoverageStates.ReviewsNotRead))
        {
            AppendTableRow(
                report,
                [
                    PullRequestMeasureLabel(row),
                    .. severalHosts ? [HostScopeLabel(row)] : Array.Empty<string>(),
                    row.SampleCount?.ToString(CultureInfo.InvariantCulture) ?? NotKnown,
                    WaitDays(row, row.MedianElapsedDays),
                    WaitDays(row, row.P85ElapsedDays),
                    WaitDays(row, row.MedianBusinessDays),
                    WaitDays(row, row.P85BusinessDays),
                ]);
        }

        // The waits the view keeps in no sprint are said by their number alone, and only when there are any:
        // they are not this sprint's, so their figures are not put beside its own. With several hosts it is the
        // number of all of them together.
        var inNoSprint = rows.Where(row => row.InNoSprint != 0 && row.SampleCount > 0 && (!severalHosts || row.HostScope == PullRequestCoverageStates.CombinedScope))
            .Select(row => $"{PullRequestMeasureLabel(row)} {row.SampleCount?.ToString(CultureInfo.InvariantCulture)}")
            .ToList();
        if (inNoSprint.Count > 0)
        {
            report.Append("\nIn no sprint's row, of everything collected, because the event fell between sprint windows or in more than one: ")
                .AppendJoin(", ", inNoSprint)
                .Append(".\n");
        }

        report.Append('\n');
        var sprintRows = rows.Where(row => row.InNoSprint == 0).ToList();
        AppendPullRequestMeasuresNotShown(report, sprintRows, severalHosts);
        AppendPullRequestHostsNotRead(report, sprintRows, severalHosts);
        AppendPullRequestHostsWithARepositoryNotRead(report, sprintRows, severalHosts);
        AppendPullRequestHostsCollectedInPart(report, sprintRows, severalHosts);
        if (severalHosts)
        {
            report.Append("- Each host has its own rows, and a combined row holds the waits of every host together: its median and P85 are taken of those waits, never of the hosts' medians or P85s.\n");
        }

        AppendPullRequestTimingExplained(report, hosts);
    }

    /// <summary>The words for a row's measure, or the measure's own name when it has none yet.</summary>
    private static string PullRequestMeasureLabel(PullRequestTimingRow row) => PullRequestMeasureLabels.GetValueOrDefault(row.Measure, row.Measure);

    /// <summary>How the report names each pull request host. A host without an entry is printed under its own name.</summary>
    private static readonly IReadOnlyDictionary<string, string> PullRequestHostLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [PullRequestHosts.GitHub] = "GitHub",
        [PullRequestHosts.Ado] = "Azure DevOps",
        [PullRequestCoverageStates.CombinedScope] = "Combined",
    };

    /// <summary>The words for a host, or for the combined scope.</summary>
    private static string PullRequestHostLabel(string hostScope) => PullRequestHostLabels.GetValueOrDefault(hostScope, hostScope);

    /// <summary>
    /// The host cell of a row: whose pull requests it is of, and, when the view says the row does not rest on
    /// a full read, that it does not. The label is the view's <c>coverage</c> in words: the report decides
    /// nothing about coverage itself.
    /// </summary>
    private static string HostScopeLabel(PullRequestTimingRow row) => HostScopeLabel(row.HostScope, row.Coverage);

    /// <summary>The same cell for any view's row that has the two columns.</summary>
    private static string HostScopeLabel(string hostScope, string coverage) => PullRequestHostLabel(hostScope) + coverage switch
    {
        PullRequestCoverageStates.FailedRead => " (last read failed)",
        PullRequestCoverageStates.NotRead => " (not read yet)",
        PullRequestCoverageStates.Partial or PullRequestCoverageStates.RepositoryNotRead => " (partial)",
        _ => "",
    };

    /// <summary>What a cell says when the view gives no count: the store does not hold what the row would count, and that is not zero.</summary>
    private const string NotKnown = "not known";

    /// <summary>
    /// A pull request figure as the table shows it: rounded to one decimal here and nowhere earlier,
    /// <see cref="NoWait"/> when the row counts no pull request, or <see cref="NotKnown"/> when the row has no count.
    /// </summary>
    private static string WaitDays(PullRequestTimingRow row, double? days) =>
        days?.ToString("F1", CultureInfo.InvariantCulture) ?? (row.SampleCount is null ? NotKnown : NoWait);

    /// <summary>
    /// The line for the waits a host has no row for in the table, by the reason the view gives
    /// (<c>coverage</c> is "reviews not read"): the store holds pull requests of the host without their
    /// reviews, because the Ops group's members could not be read when those were collected. That may have
    /// been the last collection or an earlier one, and the line claims neither. With several hosts the line names the host, and says what that makes of the
    /// combined rows. Nothing is written when no row has that reason.
    /// </summary>
    private static void AppendPullRequestMeasuresNotShown(StringBuilder report, IReadOnlyList<PullRequestTimingRow> sprintRows, bool severalHosts)
    {
        foreach (var host in sprintRows.Where(row => row.Coverage == PullRequestCoverageStates.ReviewsNotRead).GroupBy(row => row.HostScope))
        {
            report.Append(severalHosts ? $"- Not shown for {PullRequestHostLabel(host.Key)}: " : "- Not shown: ")
                .AppendJoin(", ", host.Select(PullRequestMeasureLabel))
                .Append(". The members of the Ops group could not be read at a collection of the pull requests, so reviews by the group could not be told apart from code reviews, and the reviews of the pull requests collected then were not read and have not been read since. These waits are given for no sprint until a collection reads those reviews, which takes the group's members; nothing here says that no pull request was reviewed or approved. A merge does not depend on who reviewed, and is shown.")
                .Append(severalHosts ? " The combined rows of these waits are marked partial: they hold the other hosts' waits only." : "")
                .Append('\n');
        }
    }

    /// <summary>
    /// One line for each host whose rows do not rest on a finished read, by the reason the view gives: its
    /// last collection failed, or it is configured and was never read. Either way the line says that a row
    /// without a count is not a row that counts nothing. A host that is not configured has no row and no line.
    /// The figures of a host whose last collection failed are of what the store holds, and not only of
    /// earlier collections: a read that stopped part-way stores what it had read whole.
    /// </summary>
    private static void AppendPullRequestHostsNotRead(StringBuilder report, IReadOnlyList<PullRequestTimingRow> sprintRows, bool severalHosts)
    {
        // Said of GitHub only, where reviews can be left unread for a whole host (the Ops group's members).
        // While the last collection failed, the view gives "failed read" for every measure and cannot say
        // besides that the review waits are withheld for that reason, though derive gives none then: without
        // these words the line would explain such a row by a store that holds nothing, which need not be so.
        const string ReviewRowsOfAFailedRead = ", and so do the rows of the waits for a first code review and a first code approval while the store holds pull requests whose reviews were not read, whatever earlier collections read of them";

        foreach (var host in sprintRows.Where(row => row.Coverage is PullRequestCoverageStates.FailedRead or PullRequestCoverageStates.NotRead).GroupBy(row => (row.HostScope, row.Coverage)))
        {
            var name = PullRequestHostLabel(host.Key.HostScope);
            report.Append(host.Key.Coverage == PullRequestCoverageStates.FailedRead
                    ? $"- {name} could not be read when pull requests were last collected. Its figures are of what the store holds, which may be short of what {name} has now: a read that stopped part-way keeps what it had read whole, and the rest is what earlier collections stored. Where the store holds nothing for a row, the row says \"not known\"{(host.Key.HostScope == PullRequestHosts.GitHub ? ReviewRowsOfAFailedRead : "")}: that is not a count of zero."
                    : $"- {name} is configured and has not been read yet: no collection of it has finished. Its rows say \"not known\": that is not a count of zero.")
                .Append(severalHosts ? $" The combined rows are marked partial: they leave out whatever a read of {name} would add." : "")
                .Append('\n');
        }
    }

    /// <summary>
    /// One line for each host whose rows the view gives as "repository not read": the host's last collection
    /// ended, and a repository that is configured now was added since, so nothing was asked of it. The line
    /// names the cause and what repairs it, a sync, and says that a count may be short and that a row without
    /// a count is not a row that counts nothing. The table marks such a row partial.
    /// </summary>
    private static void AppendPullRequestHostsWithARepositoryNotRead(StringBuilder report, IReadOnlyList<PullRequestTimingRow> sprintRows, bool severalHosts)
    {
        foreach (var host in sprintRows.Where(row => row.Coverage == PullRequestCoverageStates.RepositoryNotRead).Select(row => row.HostScope).Distinct())
        {
            var name = PullRequestHostLabel(host);
            report.Append($"- A repository was added to {name}'s list in the configuration since {name} was last read, so its pull requests are not in the store: run sync to read it. ")
                .Append($"Until then {name}'s rows hold only the pull requests of the repositories that were read, so a count may be short of what {name} has, and where the store holds nothing a row says \"not known\": that is not a count of zero.")
                .Append(severalHosts ? " The combined rows are marked partial: they leave out whatever that repository would add." : "")
                .Append('\n');
        }
    }

    /// <summary>
    /// One line for each host whose own rows the view marks partial: the host was read, and the sprint began
    /// before the start date its pull requests were collected under, so a pull request last active before
    /// that date is not in the store. What "last active" means is the host's: GitHub's date bounds the last
    /// update, Azure DevOps's the closing. The line says that a count may be short and that a row without a
    /// count is not a row that counts nothing. A combined row is partial for its hosts' reasons and has no line.
    /// </summary>
    private static void AppendPullRequestHostsCollectedInPart(StringBuilder report, IReadOnlyList<PullRequestTimingRow> sprintRows, bool severalHosts)
    {
        foreach (var host in sprintRows.Where(row => row.Coverage == PullRequestCoverageStates.Partial && row.HostScope != PullRequestCoverageStates.CombinedScope).Select(row => row.HostScope).Distinct())
        {
            var name = PullRequestHostLabel(host);
            report.Append($"- {name}'s pull requests are collected from a start date (collectFrom), and this sprint began before it: a pull request {(host == PullRequestHosts.Ado ? "closed" : "last updated")} before that date is not in the store. ")
                .Append($"{name}'s rows hold only what was collected, so a count may be short of what {name} has, and where nothing was collected a row says \"not known\": that is not a count of zero.")
                .Append(severalHosts ? $" The combined rows are marked partial: they leave out whatever {name} has from before that date." : "")
                .Append('\n');
        }
    }

    /// <summary>
    /// The pull request section's own notes: what the population is, where a wait starts, ends and is counted,
    /// what is not a code review, and that no figure is of a person. They stand under the
    /// table and not in the method note, so a report without the section has nothing of them.
    /// </summary>
    /// <param name="hosts">The hosts the figures are of: a host's own rules are worded only when it is one of them.</param>
    private static void AppendPullRequestTimingExplained(StringBuilder report, IReadOnlyList<string> hosts)
    {
        report
            .Append("- These are the pull requests of the configured repositories: every one of them, linked to a Jira issue or not, whoever opened it. They are not necessarily this team's pull requests, and no team is inferred from them.\n")
            .Append("- Each wait runs from the moment the pull request was first opened to the event named, and is counted once, at its full length, in the sprint whose window holds that event: a review in this sprint of a pull request opened two sprints ago counts here, with the whole wait. An event between sprint windows, or in more than one, is counted in no sprint. That is not the rule for delivered issues above, where a delivery in overlapping sprints goes to the one that started first.\n")
            .Append("- Elapsed days are the wait divided by 24 hours, weekends and holidays included. Business days are the same wait counted only on days that are neither a weekend nor a company holiday, in the team's time zone. The median is the middle wait, or the mean of the two middle ones; the P85 is the smallest wait with at least 85% of the waits at or below it (nearest rank). Each clock is ranked on its own, from the waits before any rounding, so its figures need not come from the same pull requests as the other clock's. \"Pull requests\" is the number of pull requests with a wait counted in the sprint, the same for both clocks. A pull request that has no such event yet is not in the row: it has no wait, not a wait of zero, and a row with no pull request has no figure. The figures are recorded waits, not the effort a review took.\n")
            .Append(!hosts.Contains(PullRequestHosts.GitHub) ? "" : "- A first code review is the first submitted review by someone other than the author: a comment-only review, a request for changes or an approval, also one dismissed later, made before the pull request closed. Reviews by the author, by automation and by the Ops group are not code reviews, and neither are ordinary comments. Who is in the Ops group is read when a review is first collected, so a review collected long after it was made is judged by the group as it was at that collection, not as it was when the review was made.\n")
            .Append(!hosts.Contains(PullRequestHosts.GitHub) ? "" : "- A first code approval is the first approving review by someone other than the author, made before the pull request closed. When it is also the first review, it ends both waits. A comment-only review and a request for changes are code reviews and not approvals. An approval by the Ops group is kept apart and is never a code approval, and neither is one by the author or by automation. A review that had been dismissed before it was first collected does not say what it was: it is a code review and no approval, and since it may have been one, a pull request with such a review before its first known approval has no first code approval here. An approval that was collected and dismissed afterwards stays an approval. As for code reviews, the Ops group is the one read when a review is first collected: its members today, not those at the time of an older review.\n")
            .Append(!hosts.Contains(PullRequestHosts.Ado) ? "" : AzureDevOpsExplained)
            .Append("- No pull request figure is reported per person.\n");
    }

    /// <summary>
    /// The pull requests that give the sprint no first code review, under the pull request section: one row
    /// for each host scope the view gives (each host, and the combined one when there are several), named and
    /// marked as in the table of waits, then what each column counts. These explain the number of pull
    /// requests in the first code review row and are apart from it: a count here is never a wait. A number
    /// the view does not give, because the row does not rest on a full read, is "not known" and never zero.
    /// </summary>
    private static void AppendPullRequestsWithoutReview(StringBuilder report, IReadOnlyList<PullRequestsWithoutReviewRow> rows, IReadOnlyList<string> hosts)
    {
        report.Append("\n### Without a first code review\n\n")
            .Append("Pull requests of the configured repositories that had no first code review when the sprint closed, or at the as-of time for a sprint that is still running. ")
            .Append("These are numbers of pull requests, not waits: none of them is in the first code review row above, and none is counted as a wait of zero.\n\n");
        AppendTableHead(report, "Pull requests of", "Still waiting", "Closed without one", "No activity", "Automation only", "Ops only", "Cannot be classified", "History not read");
        foreach (var row in rows)
        {
            AppendTableRow(
                report,
                HostScopeLabel(row.HostScope, row.Coverage),
                Number(row.Waiting),
                Number(row.ClosedWithoutReview),
                Number(row.NoActivity),
                Number(row.AutomationOnly),
                row.HostScope == PullRequestHosts.Ado ? "no Ops group" : Number(row.OpsOnly),
                Number(row.Unclassifiable),
                Number(row.HistoryNotRead));
        }


        // Every column that can print "not known" is looked at. Ops only is left out for the Azure DevOps
        // row alone: the view gives no number there for another reason, and the cell says "no Ops group".
        var someNotKnown = rows.Any(row => row.Waiting is null || row.ClosedWithoutReview is null || row.NoActivity is null || row.AutomationOnly is null
            || (row.OpsOnly is null && row.HostScope != PullRequestHosts.Ado) || row.Unclassifiable is null || row.HistoryNotRead is null);
        report.Append(!someNotKnown ? "\n" : "\n- \"not known\" stands where a row does not rest on a full read (the lines under the table above say which rows and why) and the store holds no such pull request: that is not a count of zero.\n");
        report
            .Append("- Still waiting: open at that moment with no first code review yet. A review made later does not take a pull request out of this sprint's number: it was waiting when the sprint closed, and its wait is counted in the sprint of the review.\n")
            .Append("- Closed without one: closed during the sprint, merged or not, with no first code review before it closed. A merge is still counted in the Merge row.\n")
            .Append("- No activity, Automation only and Ops only split the pull requests of the first two columns by what had been submitted on each before it closed. Each of those pull requests is in exactly one of the three, so the three add up to the first two columns and are not further pull requests. ")
            .Append("Ops only: something by the Ops group, whatever automation did besides").Append(hosts.Contains(PullRequestHosts.Ado) ? "; Azure DevOps has no Ops group set apart" : "")
            .Append(". Automation only: something by automation and nothing by the Ops group. No activity: nothing, or only the author's own; the pull request's history was read and holds nothing else.\n")
            .Append("- Cannot be classified: something that could have been the first code review cannot be told to be one or not, so the pull request has no first code review that can be relied on. It is in none of the columns before.\n")
            .Append("- History not read: the pull request's reviews could not be read when it was last collected, and no first code review of it was collected before that, so it cannot be said whether it was reviewed. That is not a history that was read and found empty, and the pull request is in none of the columns before.\n")
            .Append("- Like the figures above, none of these numbers is of a person.\n");
    }

    /// <summary>
    /// How the first-commit tables name a population of <c>first_commit_evidence_per_sprint</c>. One without
    /// a name here is printed under its own. The first row is of all issues only while no issue type is left
    /// out: with a type left out it says so, since Jira's own figures in the same report count that type.
    /// </summary>
    private static string FirstCommitPopulationLabel(string population, int issueTypesLeftOut) => population switch
    {
        FirstCommitPopulations.Delivered => issueTypesLeftOut == 0 ? "All issues" : "All issues but the types left out",
        FirstCommitPopulations.BriefStart => "Cycle starts with a brief visit",
        _ => population,
    };

    /// <summary>How the first column of a first-commit table is headed: whose rows the table has. The issues delivered between sprints are of the whole store (owner decision D133).</summary>
    private const string DeliveredInThisSprint = "Delivered in this sprint";
    private const string DeliveredBetweenSprints = "Delivered between sprints, in the whole store";

    /// <summary>
    /// The first-commit section (GLOSSARY: First attributed PR commit; owner decision D125). It holds numbers
    /// of issues and medians: no issue key, pull request number, commit or time of any one issue. It is
    /// written only when the derived data was built with the firstCommitEvidence setting; a report without it
    /// is what it was before. Its parts, in their order:
    /// <list type="number">
    /// <item>A table with one row for each population the view gives for the sprint, with the number of
    /// delivered issues and how many of them have an attributed pull request, one opened by the delivery, a
    /// first commit time, a first commit time before the issue was created, one after its delivery, and no
    /// first commit time but work observed by a known date; and a second table with the same rows for the
    /// issues delivered between sprints, which are of the whole store and so are not put among the sprint's
    /// own (owner decision D133). Under them: the offset to the first entry into a work status, for the
    /// issues whose cycle starts with a brief visit and for no others; a line for each table that does not
    /// rest on sources that were all read; and what the numbers mean.</item>
    /// <item>A third and a fourth table, again for the sprint and for the issues delivered between sprints,
    /// with what became of the commits Jira lists for an issue when they were looked for in the commit
    /// histories of the pull requests, and what those numbers mean (<see cref="AppendFirstCommitCandidates"/>).</item>
    /// <item>A fifth and a sixth: why an issue has no first commit time (<see cref="AppendFirstCommitReasons"/>).</item>
    /// <item>A seventh and an eighth: by which route a pull request names an issue (<see cref="AppendFirstCommitRoutes"/>).</item>
    /// <item>A last table: what each source of all those numbers was (<see cref="AppendFirstCommitSources"/>).</item>
    /// </list>
    /// The first four tables stand where the tickets that built them put them, and every table added since
    /// follows them: the notes name a table by its place ("the second table", "the third and the fourth"),
    /// in the report, the README and many tests, and a place that never moves keeps each of those sentences
    /// true. After the result come the commits, which the reasons and the routes speak of; then why an
    /// issue falls out, the question the first two tables raise; then how the issues were found; and last
    /// what was read, which every part above points to where a number may be short. Each pair of tables is
    /// followed by its own notes, and every part after the first has a heading.
    /// </summary>
    /// <param name="issueTypesLeftOut">
    /// How many issue types the setting leaves out. When it is not 0, neither table is of every delivered
    /// issue, while the delivered count and the footer's count of issues delivered between sprints are: the
    /// first row's name, a line under the tables and the line on the second table say so. With 0 none of
    /// them speaks of types.
    /// </param>
    /// <param name="aSprintIsActive">
    /// Whether a sprint of the board was active when Jira was last read: the notes on how current Jira's links
    /// are then say what is known of an issue of that sprint (owner decision D159).
    /// </param>
    private static void AppendFirstCommitEvidence(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> rows, IReadOnlyList<FirstCommitSourceRow> sources, int issueTypesLeftOut, bool aSprintIsActive)
    {
        const string View = "first_commit_evidence_per_sprint";
        var sprintRows = rows.Where(row => row.InNoSprint == 0).ToList();
        var betweenSprints = rows.Where(row => row.InNoSprint != 0).ToList();
        report.Append("\n## First commit evidence\n");
        foreach (var (delivered, table) in new[] { (DeliveredInThisSprint, sprintRows), (DeliveredBetweenSprints, betweenSprints) })
        {
            report.Append('\n');
            AppendTableHead(
                report,
                delivered,
                "Issues",
                "With an attributed pull request",
                "With one opened by the delivery",
                "With a first commit time",
                "First commit before the issue was created",
                "First commit after the delivery",
                "Work observed by a known date");
            foreach (var row in table)
            {
                AppendTableRow(
                    report,
                    FirstCommitPopulationLabel(row.Population, issueTypesLeftOut),
                    Count(row.IssueCount, View),
                    Number(row.AttributedIssueCount),
                    Number(row.OpenedByDeliveryIssueCount),
                    Number(row.FirstCommitIssueCount),
                    Number(row.CommitPredatesCreationIssueCount),
                    Number(row.CommitAfterDeliveryIssueCount),
                    Number(row.WorkObservedIssueCount));
            }
        }

        report.Append('\n');
        if (issueTypesLeftOut > 0)
        {
            report.Append("- Issues of the ").Append(issueTypesLeftOut.ToString(CultureInfo.InvariantCulture)).Append(issueTypesLeftOut == 1 ? " issue type" : " issue types")
                .Append(" listed under excludedIssueTypeIds of firstCommitEvidence are in no table and in no number of this section. ")
                .Append("Jira's own figures count them where the tool collects the type, which it does not for a sub-task, an epic or a type above epics: ")

                // The footer's line on brief starts is there exactly when the rows of the brief starts are: a
                // status listed for brief visits has the work role (cycle_starts_with_brief_visit_per_sprint).
                .Append(sprintRows.Any(row => row.Population == FirstCommitPopulations.BriefStart)
                    ? "the number of delivered issues above, the footer's number of issues delivered between sprints and its number of delivered issues whose cycle starts with a brief visit can be larger than the tables' for that reason.\n"
                    : "the number of delivered issues above and the footer's number of issues delivered between sprints can be larger than the tables' for that reason.\n");
        }

        report.Append("- The second table is of the issues delivered between sprint windows, in the whole store").Append(issueTypesLeftOut > 0 ? ", but for the types left out" : "")
            .Append(": they are in no sprint's rows, and the table is the same in every sprint's report.\n");
        AppendFirstCommitOffset(report, sprintRows, betweenSprints);
        AppendFirstCommitSourcesNotRead(report, sprintRows);
        AppendFirstCommitBetweenSprintsNotRead(report, betweenSprints);
        AppendFirstCommitEvidenceExplained(report, sprintRows, betweenSprints, sources, aSprintIsActive);
        AppendFirstCommitCandidates(report, sprintRows, betweenSprints, sources, issueTypesLeftOut, aSprintIsActive);
        AppendFirstCommitReasons(report, sprintRows, betweenSprints, issueTypesLeftOut);
        AppendFirstCommitRoutes(report, sprintRows, betweenSprints, issueTypesLeftOut);
        AppendFirstCommitSources(report, sources);
    }

    /// <summary>How the table of sources names the two sources that are not a pull request host.</summary>
    private static readonly IReadOnlyDictionary<string, string> FirstCommitSourceLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [FirstCommitSources.JiraDevelopmentLinks] = "Pull requests Jira lists",
        [FirstCommitSources.JiraCommitLinks] = "Commits Jira lists",
    };

    /// <summary>Whether a source of <c>first_commit_source_per_sprint</c> is one of the two of Jira's, and not a pull request host.</summary>
    private static bool IsOfJira(string source) => FirstCommitSourceLabels.ContainsKey(source);

    /// <summary>
    /// A cell of the table of sources: the view's <c>state</c> in words. The report decides nothing about a
    /// source itself. A host is read; what Jira lists is held for each issue or not, so its words differ.
    /// </summary>
    private static string FirstCommitSourceState(FirstCommitSourceRow row) => (IsOfJira(row.Source), row.State) switch
    {
        (false, PullRequestCoverageStates.Read) => "read",
        (false, FirstCommitSourceStates.FromAStartDate) => "read from a start date",
        (false, PullRequestCoverageStates.Partial) => "read in part",
        (true, PullRequestCoverageStates.Read) => "held for every issue",
        (true, PullRequestCoverageStates.Partial) => "not held for every issue",
        (false, PullRequestCoverageStates.FailedRead) => "last read failed",
        (false, PullRequestCoverageStates.NotRead) => "not read yet",
        _ => row.State,
    };

    /// <summary>
    /// What the section's numbers were read from, source by source (the spec's "Report": mark sources not read
    /// or failed; ticket 08): the section's last table, with one row for each pull request host, one for the
    /// pull requests Jira lists for an issue and one for the commits it lists, and what each was for the
    /// sprint's rows and for the rows of the issues delivered between sprints. It is written in every
    /// report, also when everything was read: that a source was read is what makes a 0 above a count of
    /// none found. Two notes say what the table is and what its words for a source that was read mean. After
    /// them comes one note for each source that is in another state in either column, by that state: what
    /// it means and, where a command repairs it, which. Each such note is written only for a source in that
    /// state, so each is true where it stands; none says that a number may be short, which is said under
    /// the tables it is true of and only for rows that have an issue (owner decision D131). What Jira lists
    /// has two things said of it apart: whether it is held for the issues of each column's rows, which is
    /// all those rows rest on (owner decision D138), and what its last read came to when that failed or
    /// never ran, which is of the whole store and makes no row read in part by itself.
    /// </summary>
    private static void AppendFirstCommitSources(StringBuilder report, IReadOnlyList<FirstCommitSourceRow> sources)
    {
        report.Append("\n### What was read\n\n");

        // The cells are words, so the columns are not set to the right as those of numbers are.
        AppendTableRow(report, "Source", "This sprint's rows", "Rows of the issues delivered between sprints");
        report.Append("| --- | --- | --- |\n");
        var bySource = sources.GroupBy(row => row.Source).ToList();
        foreach (var source in bySource)
        {
            AppendTableRow(
                report,
                FirstCommitSourceLabels.GetValueOrDefault(source.Key) ?? PullRequestHostLabel(source.Key),
                string.Join(", ", source.Where(row => row.InNoSprint == 0).Select(FirstCommitSourceState)),
                string.Join(", ", source.Where(row => row.InNoSprint != 0).Select(FirstCommitSourceState)));
        }

        report
            .Append("\n- The table says what each source of this section's numbers was when they were built. The first two tables, and the seventh and the eighth, rest on the pull request hosts and on the pull requests Jira lists among an issue's development links. ")
            .Append("The third and the fourth rest on the commits Jira lists there as well, and so do the fifth and the sixth.\n")
            .Append("- \"Read\" is said of a host whose last read ended, went through every repository configured for it and ran with this evidence turned on, when no start date counts against the column's rows. ")
            .Append("\"Held for every issue\" is said of the pull requests Jira lists, and of the commits it lists, when the store holds them for every issue in the column's rows as the issue is now, whatever became of the last read of them.\n");

        foreach (var source in bySource)
        {
            var states = source.Select(row => row.State).ToHashSet(StringComparer.Ordinal);
            if (IsOfJira(source.Key))
            {
                // What the rows rest on is whether the kind is held for their own issues, and nothing else
                // of the source (owner decision D138): the first note is of that. What the last read came
                // to is of the whole store, and is said as such: a failed read makes read in part only the
                // rows that have an issue it left without the kind, and the table says which those are.
                // The two kinds are read apart, and what rests on each differs (owner decision D142): every
                // number of the first two tables rests on the pull requests, and only the numbers of the
                // commits on the commits.
                var ofLinks = source.Key == FirstCommitSources.JiraDevelopmentLinks;
                var what = ofLinks ? "The pull requests Jira lists" : "The commits Jira lists";
                var lastRead = source.Select(row => row.SourceState).ToHashSet(StringComparer.Ordinal);
                report
                    .Append(!states.Contains(PullRequestCoverageStates.Partial) ? "" :
                        $"- {what} are not held for every issue: for an issue in the column's rows Jira did not give them when it was asked, or they were not asked for since the issue was fetched or last changed, or since the configured repositories or a host's address changed. "
                        + (ofLinks
                            ? "Such an issue makes read in part the rows of the sprint it was delivered in, or the rows of the issues delivered between sprints, and no other sprint's.\n"
                            : "Such an issue makes read in part the numbers that rest on the commits, and those only in the rows of the sprint it was delivered in, or in the rows of the issues delivered between sprints.\n"))
                    .Append(!lastRead.Contains(PullRequestCoverageStates.FailedRead) ? "" :
                        $"- {what}: their last read failed, and the command that read them said how. That is said of the whole store. The table says for which rows they are not held for every issue: "
                        + (ofLinks ? "only those rows are read in part for it.\n" : "only the numbers that rest on the commits, in those rows, are read in part for it.\n"))
                    .Append(!lastRead.Contains(PullRequestCoverageStates.NotRead) ? "" :
                        $"- {what} are not read yet: no read of them has ended or failed. The table says for which rows that leaves an issue without them.\n");
                continue;
            }

            var name = PullRequestHostLabel(source.Key);
            report
                .Append(!states.Contains(FirstCommitSourceStates.FromAStartDate) ? "" :
                    $"- {name} is read from a start date: its pull requests are collected from a start date (collectFrom), and one {(source.Key == PullRequestHosts.Ado ? "closed" : "last updated")} before it is not collected. "
                    + "That counts against a sprint that began before the date, and against the issues delivered between sprints in every sprint's report: no sprint that began after the date says of them that their pull requests are all in the store.\n")
                .Append(!states.Contains(PullRequestCoverageStates.Partial) ? "" :
                    $"- {name} is read in part: its last read ran without this evidence turned on, or did not go through a repository that is configured now. Run sync to read what is missing.\n")
                .Append(!states.Contains(PullRequestCoverageStates.FailedRead) ? "" :
                    $"- {name}'s last read failed: {name} could not be read when pull requests were last collected. The store holds what that read had read whole before it stopped and, of the pull requests it did not write, what earlier reads brought in; "
                    + "a pull request it stored as one whose commits could not be read is held without them, also when an earlier read had them.\n")
                .Append(!states.Contains(PullRequestCoverageStates.NotRead) ? "" :
                    $"- {name} is not read yet: it is configured, and no read of it has ended or failed.\n");
        }
    }

    /// <summary>
    /// By which route a pull request names an issue (the spec's "Report"; ticket 08): a seventh and an eighth
    /// table, for the issues delivered in the sprint and for those delivered between sprints, each with the
    /// rows of the first two. A row gives how many issues a pull request of the configured repositories names
    /// by a key in its source branch name, by a key in its title and through a link in Jira, and how many by
    /// any of the three. The routes overlap, so the last column is counted for itself and is never the sum
    /// of the others. A route names an issue whether or not the pull request is attributed to it: the second
    /// note says where the difference to the first two tables lies.
    /// </summary>
    private static void AppendFirstCommitRoutes(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> sprintRows, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints, int issueTypesLeftOut)
    {
        report.Append("\n### By which route a pull request names an issue\n");
        foreach (var (delivered, table) in new[] { (DeliveredInThisSprint, sprintRows), (DeliveredBetweenSprints, betweenSprints) })
        {
            report.Append('\n');
            AppendTableHead(report, delivered, "Key in the source branch", "Key in the title", "Link in Jira", "By any route");
            foreach (var row in table)
            {
                AppendTableRow(
                    report,
                    FirstCommitPopulationLabel(row.Population, issueTypesLeftOut),
                    Number(row.KeyInBranchIssueCount),
                    Number(row.KeyInTitleIssueCount),
                    Number(row.JiraLinkIssueCount),
                    Number(row.AnyRouteIssueCount));
            }
        }

        report
            .Append("\n- The seventh and the eighth table count the issues that a pull request of the configured repositories names, by the route that names them: ")
            .Append("the issue's key is in the pull request's source branch name, or in its title, or Jira lists the pull request among the issue's development links. ")
            .Append("The routes overlap: an issue named by two of them is in both columns, and once under \"By any route\", so the three need not add up to it.\n")
            .Append("- An issue named by a route has an attributed pull request in the first two tables unless every pull request that names it has another issue's key found for it as well, or is one Jira lists that the store does not hold: ")
            .Append("such an issue is under \"Conflicting attribution\" or \"History missing\" in the fifth and the sixth table. ")
            .Append("The other way round, an issue under either of those need not be named by a route: a key that two stored issues have names neither of them, by any route, and a pull request or a link with that key can still put either of them under one of the two.\n");

        // These counts rest on the hosts and on the pull request links, as the first two tables do, and
        // not on the commits Jira lists. Nothing is said of rows with no issue (owner decision D131).
        if (sprintRows.Concat(betweenSprints).Any(ReadInPartWithIssues))
        {
            report.Append("- Where a source was not read in full (the table under \"What was read\"), a number in these two tables may be short of what the sources have, and \"not known\" stands where the store holds nothing: that is not a count of zero.\n");
        }
    }

    /// <summary>
    /// Why an issue has no first commit time (the spec's "Report"; ticket 08): a fifth and a sixth table, for
    /// the issues delivered in the sprint and for those delivered between sprints, each with the rows of the
    /// first two. A row gives how many issues have no first commit time and, of those, how many for each of
    /// the spec's eight reasons. An issue is in exactly one column. "No match" is the one column that says
    /// something was looked for everywhere and not found, so it is kept apart from an issue nothing was found
    /// for by a search that was not of everything: that one is under "No match, search not complete", and is
    /// never taken for an issue without a pull request. The notes say what each column counts, in words that
    /// hold whatever was read: only "No match" claims a full read, and the view gives it only then.
    /// </summary>
    private static void AppendFirstCommitReasons(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> sprintRows, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints, int issueTypesLeftOut)
    {
        report.Append("\n### Why an issue has no first commit time\n");
        foreach (var (delivered, table) in new[] { (DeliveredInThisSprint, sprintRows), (DeliveredBetweenSprints, betweenSprints) })
        {
            report.Append('\n');
            AppendTableHead(
                report,
                delivered,
                "Without a first commit time",
                "No match",
                "No match, search not complete",
                "Outside scope",
                "Candidate only",
                "Conflicting attribution",
                "Opened after the delivery only",
                "First pull request ambiguous",
                "History missing",
                "No usable date");
            foreach (var row in table)
            {
                AppendTableRow(
                    report,
                    FirstCommitPopulationLabel(row.Population, issueTypesLeftOut),
                    Number(row.NoFirstCommitIssueCount),
                    Number(row.NoMatchIssueCount),
                    Number(row.NoMatchSearchIncompleteIssueCount),
                    Number(row.OutsideScopeIssueCount),
                    Number(row.CandidateOnlyIssueCount),
                    Number(row.ConflictingAttributionIssueCount),
                    Number(row.PostDeliveryOnlyIssueCount),
                    Number(row.AmbiguousFirstPrIssueCount),
                    Number(row.MissingHistoryIssueCount),
                    Number(row.UnusableDateIssueCount));
            }
        }

        report
            .Append("\n- The fifth and the sixth table say why an issue has no first commit time. \"Without a first commit time\" is the number of such issues, and each of them is counted once, in one of the columns after it.\n")
            .Append("- No match: no pull request of the configured repositories names the issue by its key or through a link in Jira, Jira lists none for it outside those repositories, and no commit Jira lists for it is in a commit history the store holds; ")
            .Append("and for this issue nothing that could say otherwise was left unread: the hosts and the pull requests Jira lists were read for its row (the table under \"What was read\"), ")
            .Append("the commits Jira lists for the issue itself are held, and where it lists one, every history that could hold it was read whole (the third and the fourth table). ")
            .Append("Such an issue may be one that needed no code: nothing here says that a delivered issue had a pull request.\n")
            .Append("- No match, search not complete: nothing was found for the issue either, and that is not a finding that there is nothing: a source of its row was not read in full, or the commits Jira lists for it are not held as the issue is now, or one of them was looked for and the search was not complete.\n")
            .Append("- Outside scope: Jira lists for the issue a pull request outside the configured repositories, which the tool does not read, and nothing else was found for it.\n")
            .Append("- Candidate only: a commit Jira lists for the issue is in the commit history of a pull request, and no pull request of the configured repositories was found that names the issue by its key or through a link. A shared commit attributes nothing.\n")
            .Append("- Conflicting attribution: every pull request of the configured repositories that names the issue has another issue's key found for it as well, so none is attributed to it.\n")
            .Append("- Opened after the delivery only: every pull request attributed to the issue was opened after the issue was delivered. Such a pull request is kept and never gives the first commit time.\n")
            .Append("- First pull request ambiguous: of the pull requests attributed to the issue, several were opened at the same moment, the earliest of those opened by its delivery, and their commit histories do not all give the same earliest author time.\n")
            .Append("- History missing: the commit history of the issue's first pull request was not read, could not be read or cannot be shown to be whole. ")
            .Append("An issue for which Jira lists a pull request of a configured repository that the store does not hold, and lists it for no other issue, is counted here too, whatever else holds of it: that pull request may be its first. One Jira lists for two issues or more is attributed to none of them, as a pull request with two keys found for it is.\n")
            .Append("- No usable date: the commit history of the issue's first pull request was read whole and gives no earliest author time: it lists no commit, or a commit in it has no author time.\n");

        // Every column but "No match" says what was found, so it holds whatever was read; what a read in
        // part changes is that more could be found. That is said only where a row with issues rests on
        // something that was not read (owner decision D131), and in the words that are true of what was
        // not read. Where the hosts or the pull request links were not all read, an issue could be under
        // any other reason, or have a first commit time. Where only the commits Jira lists are not held,
        // a commit can move an issue among the first four reasons, and nothing more: it gives no first
        // commit time (owner decision D142). So that is said only where such a row has an issue whose
        // commits are not held and that a commit could move (the view's
        // commits_could_change_reason_issue_count), which is also the only place where "not known" stands
        // under one of the two columns that rest on the commits.
        var withIssues = sprintRows.Concat(betweenSprints).Where(row => row.IssueCount > 0).ToList();
        if (withIssues.Any(row => row.Coverage == PullRequestCoverageStates.Partial))
        {
            report.Append("- Where a source was not read in full (the table under \"What was read\"), these are the reasons by what the store holds: with everything read an issue could be under another reason, or have a first commit time. ")
                .Append("\"Not known\" stands where the store holds nothing for a number that rests on what was not read: that is not a count of zero.\n");
        }
        else if (withIssues.Any(row => row.CommitsCouldChangeReasonIssueCount > 0))
        {
            report.Append("- Where the commits Jira lists are not held for every issue (the table under \"What was read\"), the first four reasons are by what the store holds: ")
                .Append("with those commits held, an issue under \"No match, search not complete\" or \"Outside scope\" could be under \"No match\" or \"Candidate only\", and one under \"Candidate only\" under another of the first four. ")
                .Append("\"Not known\" stands under \"No match\" and \"Candidate only\" where the store holds none and such an issue could be one: that is not a count of zero.\n");
        }
    }

    /// <summary>
    /// The second part of the first-commit section, after the notes on the first two tables: a third and a fourth
    /// table with what became of the commits Jira lists among an issue's development links when each was
    /// looked for, by its SHA, in the commit history of every collected pull request (GLOSSARY: Issue; the
    /// spec's "Shared SHA"), and the notes on them. One table for the issues delivered in the sprint and one
    /// for those delivered between sprints, each with the rows of the first two. A row gives how many issues
    /// have such a commit in one of the histories the store holds, in several, in none after a search of
    /// everything that could hold it, and how many the search could not be finished for; and how many have such a commit in
    /// a pull request that is theirs by a key or a link. They are numbers of issues: no SHA, no pull request
    /// and nothing of any one issue. Both tables are written also when no issue has such a commit, as the
    /// second table is written when it has no issue.
    /// </summary>
    private static void AppendFirstCommitCandidates(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> sprintRows, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints, IReadOnlyList<FirstCommitSourceRow> sources, int issueTypesLeftOut, bool aSprintIsActive)
    {
        report.Append("\n### Commits Jira lists for an issue\n");
        foreach (var (delivered, table) in new[]
        {
            ("Commits Jira lists for the issues delivered in this sprint", sprintRows),
            ("Commits Jira lists for the issues delivered between sprints, in the whole store", betweenSprints),
        })
        {
            report.Append('\n');
            AppendTableHead(report, delivered, "Found in one pull request", "Found in several pull requests", "In none", "Search not complete", "In a pull request of the issue");
            foreach (var row in table)
            {
                AppendTableRow(
                    report,
                    FirstCommitPopulationLabel(row.Population, issueTypesLeftOut),
                    Number(row.SingleCandidateIssueCount),
                    Number(row.MultipleCandidatesIssueCount),
                    Number(row.NoCandidateIssueCount),
                    Number(row.CandidateLookupIncompleteIssueCount),
                    Number(row.CandidateCorroboratesIssueCount));
            }
        }

        report.Append('\n');

        // The commits Jira lists are a read of their own (owner decision D142). When they are not held for
        // every issue, that is said of them and of the table it is true of: the third rests on the commits
        // of the sprint's issues and the fourth on those of the issues delivered between sprints (owner
        // decision D138), so one can be whole while the other is not. The first two tables do not rest on
        // them, and the lines above say nothing of commits. Nothing is written for rows with no issue,
        // whose counts are 0 whatever was read (owner decision D131).
        static bool CommitsNotHeld(FirstCommitEvidenceRow row) => row.CommitLinkCoverage == PullRequestCoverageStates.Partial && row.IssueCount > 0;
        var (ofTheThird, ofTheFourth) = (sprintRows.Any(CommitsNotHeld), betweenSprints.Any(CommitsNotHeld));
        if (ofTheThird || ofTheFourth)
        {
            var (tables, there) = (ofTheThird, ofTheFourth) switch
            {
                (true, true) => ("the third and the fourth table", "in them"),
                (true, false) => ("the third table", "in it"),
                _ => ("the fourth table", "in it"),
            };
            report.Append("- The commits Jira lists are not held for every issue as the issue is now: what Jira says of an issue's commits could not be read, or was not asked for since the issue was fetched or last changed. ")
                .Append($"So a number in {tables} may be short of what Jira has, and \"not known\" stands {there} where the store holds nothing: that is not a count of zero. ")
                .Append("The first two tables do not rest on those commits.\n");
        }

        // These counts rest on the hosts and on the pull request links as well: a pull request a host was not
        // read for can hold a commit Jira lists. Said only where a row with issues rests on one not read in
        // full (owner decision D131), as under the first two tables; never in a note that is always written.
        if (sprintRows.Concat(betweenSprints).Any(ReadInPartWithIssues))
        {
            report.Append("- Where a host or the pull requests Jira lists were not read in full (the table under \"What was read\"), a number in the third and the fourth table may be short of what the sources have too, and \"not known\" stands where the store holds nothing: that is not a count of zero.\n");
        }

        report
            .Append("- The third and the fourth table are of the commits Jira lists among an issue's development links. Each is looked for by its SHA in the commit history of every collected pull request of the configured repositories, ")
            .Append("whatever the pull request's branch name and title, and whether it was merged, closed without a merge or is still open. ")
            .Append("An issue is counted once: under one pull request when one of those histories holds such a commit, under several when more than one does, and under none when none does and everything that could hold one was read whole. ")
            .Append("The search is not complete when no pull request was found and a commit history was not read whole, or a host was not read in full, ")
            .Append("or a host's pull requests are collected from a start date (collectFrom), whenever the issue was delivered: a pull request of any age can hold the commit; ")
            .Append("or when the commits Jira lists for the issue are not held as the issue is now. That is not a search that found none. ")
            .Append("An issue whose commits Jira lists are held, as the issue is now, and for which Jira lists none is in none of the four.\n")

            // A commit that was found was found in the histories the store holds (owner decision D144). Where the search for it
            // was not of everything, that says nothing of the pull requests that were not read: so the
            // section never says that one pull request alone holds a commit, and says here that more may.
            .Append(sprintRows.Concat(betweenSprints).Any(row => row.MoreCandidatesPossibleIssueCount > 0)
                ? "- For some of the issues counted under one pull request or under several, the search was not of everything, for one of the reasons just given: more pull requests may hold such a commit than were found.\n"
                : "")
            .Append("- A pull request that holds such a commit is a candidate for the issue and no more: a commit two things share does not say that the pull request is the issue's. ")
            .Append("Holding the commit does not put it among the issue's pull requests in the first two tables, gives the issue no first commit time and no offset, and never makes it the issue's first pull request; ")
            .Append("and it takes no pull request from an issue that has one by its key or by a link. ")
            .Append("The last column counts the issues of which a pull request that is the issue's own, by a key or a link, holds such a commit: there the commit agrees with the key or the link, and the pull request is still counted once.\n")

            // How current the commits are is said only where they are held, as the issue is now, for every
            // issue in the report's rows (owner decision D137, which speaks of what Jira links to an issue):
            // while they are not, the line above and the table of sources say that instead. The sentence
            // says the same of the links to pull requests, so they have to be held as well: the two are read
            // apart (owner decision D142), and one can have failed while the other was read. The issues of the
            // active sprint are read at every sync (owner decision D159), as the links' note says.
            .Append(AsOfEachIssuesLastChange(sources, FirstCommitSources.JiraCommitLinks, sprintRows, betweenSprints) && AsOfEachIssuesLastChange(sources, FirstCommitSources.JiraDevelopmentLinks, sprintRows, betweenSprints)
                ? "- The commits Jira lists are as of each issue's last change in Jira, as its links to pull requests are"
                    + (aSprintIsActive ? ", and those of an issue of the active sprint as of the last sync or backfill that read them" : "")
                    + ": they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
                    + "A commit that names an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: "
                    + "one made after the issue's sprint has closed can wait for it.\n"
                : "");
    }

    /// <summary>
    /// The lines on the offset between the first commit time and the first entry into a work status, for the
    /// issues whose cycle starts with a brief visit: one for those delivered in the sprint and one for those
    /// delivered between sprints. Each says how many have an offset, the median of the offsets in elapsed
    /// hours to one decimal, negative when the commit is the earlier, and on which side of the entry the
    /// commits lie. The first line says what an offset is. The sentence on how many have one claims no more
    /// than that, and the last sentence gives a necessary condition only: neither says that every issue with
    /// both times has an offset, so both stay true whether or not derive gives one to an issue whose first
    /// commit time is after its delivery. Nothing is written for rows the view does not give, which is when
    /// no status listed for brief visits has the work role.
    /// </summary>
    private static void AppendFirstCommitOffset(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> sprintRows, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints)
    {
        if (sprintRows.FirstOrDefault(row => row.Population == FirstCommitPopulations.BriefStart) is { } ofTheSprint)
        {
            report.Append("- Offset for the issues whose cycle starts with a brief visit: ").Append(FirstCommitOffsets(ofTheSprint))
                .Append(" The offset is the first commit time minus the first entry into a work status, in elapsed hours: a negative offset means the commit is the earlier of the two. ")
                .Append("An issue has an offset only when both times are there to compare: a missing one is never filled in from the other.\n");
        }

        if (betweenSprints.FirstOrDefault(row => row.Population == FirstCommitPopulations.BriefStart) is { } inNoSprint)
        {
            report.Append("- Offset for the issues delivered between sprints whose cycle starts with a brief visit: ").Append(FirstCommitOffsets(inNoSprint)).Append('\n');
        }
    }

    /// <summary>
    /// What a row of the brief-start issues gives of the offsets: how many have one, their median, and how
    /// many first commit times lie before, at and after the first entry. The three counts are the view's,
    /// taken from the times and not from the rounded median (owner decision D129).
    /// </summary>
    private static string FirstCommitOffsets(FirstCommitEvidenceRow briefStart) => briefStart switch
    {
        { PairCount: null } => "it is not known how many have one, so no median is given.",
        { PairCount: 0 } or { MedianOffsetHours: null } => "none has one, so there is no median.",
        _ => $"{(briefStart.PairCount == 1 ? "1 has one" : $"{briefStart.PairCount.Value.ToString(CultureInfo.InvariantCulture)} have one")}, and the median offset is {Hours(briefStart.MedianOffsetHours.Value)} hours. "
            + $"First commit time before the first entry into a work status: {Number(briefStart.CommitBeforeEntryCount)}; at the same moment: {Number(briefStart.CommitAtEntryCount)}; after it: {Number(briefStart.CommitAfterEntryCount)}.",
    };

    /// <summary>
    /// One line when a row of the sprint does not rest on sources that were all read whole (the view's
    /// <c>coverage</c> is "partial"): a count may then be short, a number the store cannot give reads "not
    /// known" and never 0, and the first pull request of an issue is the first one collected (owner
    /// decisions D124 and D125). Which source it is, and why, is in the table of sources at the end of the
    /// section (<see cref="AppendFirstCommitSources"/>): the line points there and names no reason itself,
    /// so it is true whichever it is. Nothing is written when every row is complete, or when no partial row
    /// has an issue in it: every count of such a row is 0 and rests on no source (owner decision D131), so
    /// no number can be short.
    /// </summary>
    private static void AppendFirstCommitSourcesNotRead(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> rows)
    {
        if (rows.Any(ReadInPartWithIssues))
        {
            report.Append("- The sources of this evidence were not all read for this sprint: the table under \"What was read\" says which, and why. ")
                .Append("So a number here may be short of what the sources have, and \"not known\" stands where the store holds nothing: that is not a count of zero. ")
                .Append("An issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n");
        }
    }

    /// <summary>
    /// The same line for the second table, of the issues delivered between sprints, when it has a row with
    /// issues that does not rest on sources that were all read whole. It is written whatever the sprint's
    /// own rows are, in one wording: what the second table rests on differs from what the sprint's rows rest
    /// on in a host's start date, which always counts against it (owner decision D124), and in the issues
    /// whose links from Jira have to be held (owner decision D138), and the table of sources has a column
    /// for each. Nothing is written when the second table's rows are complete or have no issue.
    /// </summary>
    private static void AppendFirstCommitBetweenSprintsNotRead(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints)
    {
        if (!betweenSprints.Any(ReadInPartWithIssues))
        {
            return;
        }

        report.Append("- The sources of this evidence were not all read for the issues delivered between sprints: the table under \"What was read\" says which, and why. ")
            .Append("So a number in the second table may be short of what the sources have, and \"not known\" stands in it where the store holds nothing: that is not a count of zero. ")
            .Append("In that table an issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n");
    }

    /// <summary>
    /// Whether a row has a count that may be short: it does not rest on sources that were all read whole, and
    /// it has an issue in it. A row with no issue has 0 in every count whatever was read (owner decision D131).
    /// </summary>
    private static bool ReadInPartWithIssues(FirstCommitEvidenceRow row) => row.Coverage == PullRequestCoverageStates.Partial && row.IssueCount > 0;

    /// <summary>
    /// The first-commit section's own notes: which pull requests are an issue's, which one gives the first
    /// commit time and what a tie gives, what is done with a time before the issue's creation and with one
    /// after its delivery, what "work observed by a known date" says, and that no Jira figure changes.
    /// </summary>
    /// <remarks>
    /// One note is there exactly when the pull requests Jira lists are known to be as of each issue's last
    /// change (<see cref="AsOfEachIssuesLastChange"/>): how current they are (owner decision D137). That is
    /// the links' own state and no host's, so a host with a start date does not keep the note away. While they
    /// are not held for every issue the table of sources says so, and the section does not say of links that
    /// are not held, or that an issue has outgrown, as of when they are. It states the rule of owner decision
    /// D159 too: the issues of the active sprint are read at every sync. Only while a sprint was active when
    /// Jira was last read (<paramref name="aSprintIsActive"/>) does it say that such an issue's links are as
    /// of the last sync that read them, which is all that is known of them: that sync's read may have stopped
    /// before the issue, or kept what the store held of it (owner decisions D154 and D156).
    /// </remarks>
    private static void AppendFirstCommitEvidenceExplained(StringBuilder report, IReadOnlyList<FirstCommitEvidenceRow> sprintRows, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints, IReadOnlyList<FirstCommitSourceRow> sources, bool aSprintIsActive)
    {
        var linksWereRead = AsOfEachIssuesLastChange(sources, FirstCommitSources.JiraDevelopmentLinks, sprintRows, betweenSprints);
        report
            .Append("- An issue's pull requests are those of the configured repositories for which the issue's key and no other key is found: in the source branch name, in the title, or through a link to the pull request among an issue's development links in Jira, which stands for that issue's key. ")
            .Append("Of those opened by the moment the issue was delivered, the one opened first gives the first commit time: the earliest author time in its commit history, whether it was merged or closed without a merge since, or is still open. ")
            .Append("A pull request opened later never replaces it, and several opened at the same earliest moment give the time only when the history of every one of them gives an earliest author time and it is the same moment: otherwise the issue has no first commit time, since none of them is chosen over another.\n")
            .Append(linksWereRead
                ? "- Jira's development links are as of each issue's last change in Jira"
                    + (aSprintIsActive ? ", and those of an issue of the active sprint as of the last sync or backfill that read them" : "")
                    + ": they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
                    + "A pull request linked to an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: "
                    + "one linked after the issue's sprint has closed can wait for it.\n"
                : "")
            .Append("- A first commit time before the issue was created is kept as it is, and is counted in its own column: it is not moved to the creation time.\n")
            .Append("- A first commit time after the issue was delivered is kept as it is too, and is counted in its own column. It is compared with nothing: such an issue is in no offset, and its time is not moved to the delivery. A first commit time at the very moment of the delivery is not after it.\n")
            .Append("- Work observed by a known date: the issue has no first commit time for want of a history or of a usable date (the columns \"History missing\" and \"No usable date\" of the fifth and the sixth table), ")
            .Append("and the commit history of another pull request of the issue, opened by the delivery, gives an earliest author time that is not after the delivery: ")
            .Append("another than its first pull request or, where Jira lists for it alone a pull request that the store does not hold, any that the store holds. ")
            .Append("That time says work existed by then. It is not the first commit time, and such an issue is in no offset.\n")
            .Append("- This stands beside the Jira figures above and changes none of them. The first entry into a work status is the one Jira recorded, also for an issue whose cycle time is left out because its cycle starts with a brief visit.\n")
            .Append("- A commit time says that work existed by that moment, not how much effort it took. No figure here is reported per person.\n");
    }

    /// <summary>
    /// Whether what Jira lists of one kind (the pull requests, or the commits) is held, as the issue is now,
    /// for every issue in the report's rows: the view gives it as read both for the sprint's rows and for
    /// those of the issues delivered between sprints. Only then is it true of every issue the section counts
    /// that what the store holds of it is as of the issue's last change.
    /// </summary>
    private static bool HeldForEveryIssue(IReadOnlyList<FirstCommitSourceRow> sources, string source) =>
        sources.Any(row => row.Source == source) && sources.Where(row => row.Source == source).All(row => row.State == PullRequestCoverageStates.Read);

    /// <summary>
    /// Whether what Jira lists of one kind is known to be as of each issue's last change, which the notes of
    /// owner decision D137 say: it is held for every issue in the report's rows (<see cref="HeldForEveryIssue"/>),
    /// each of them by a read of it that was not one that failed and kept what the store held (owner decisions
    /// D154 and D156: such an issue is held, but was not read again at its last read, so the notes' "read
    /// again" would not be true of it), and something of it was read. Rows with no issue are held for every
    /// issue of theirs whatever was read, so then it takes a last read of the kind that ended, over the whole
    /// store: of a kind never read, or whose last read failed, nothing is said as of when it was read while no
    /// row has an issue.
    /// </summary>
    private static bool AsOfEachIssuesLastChange(IReadOnlyList<FirstCommitSourceRow> sources, string source, IReadOnlyList<FirstCommitEvidenceRow> sprintRows, IReadOnlyList<FirstCommitEvidenceRow> betweenSprints) =>
        HeldForEveryIssue(sources, source)
        && sources.Where(row => row.Source == source).All(row => row.KeptIssueCount == 0)
        && (sprintRows.Concat(betweenSprints).Any(row => row.IssueCount > 0) || sources.Any(row => row.Source == source && row.SourceState == PullRequestCoverageStates.Read));

    /// <summary>
    /// An offset in elapsed hours as the report shows it: to one decimal, rounded here and nowhere earlier.
    /// It is rounded as a decimal number, half away from zero: an offset of 27 minutes is 0.45 hours and is
    /// shown as 0.5, and one of 9 minutes, 0.15 hours, as 0.2. A binary number holds such a value only
    /// nearly, so rounding it as it is would give 0.4 or 0.5 by which side the nearest binary value fell on.
    /// It is first written with 15 significant digits, which every value a double holds keeps as it was
    /// written and which drops what the binary form added; a midpoint of two tenths is a whole odd number
    /// of three minutes, far coarser than that. One that rounds to zero is printed as <c>0.0</c>, never
    /// <c>-0.0</c> (owner decision D129): the sign of such an offset is not a figure, and which side the
    /// commit fell on is counted from the times themselves.
    /// </summary>
    private static string Hours(double hours) =>
        Math.Round(decimal.Parse(hours.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture), 1, MidpointRounding.AwayFromZero)
            .ToString("F1", CultureInfo.InvariantCulture) is var shown && shown == "-0.0" ? "0.0" : shown;

    /// <summary>A number of pull requests, zero too, or <see cref="NotKnown"/> when the view gives none.</summary>
    private static string Number(long? pullRequests) => pullRequests?.ToString(CultureInfo.InvariantCulture) ?? NotKnown;

    /// <summary>
    /// What the figures mean, with each rule as the glossary and the owner's decisions state it. It says that
    /// no person is named (<see cref="NoPersonIsNamed"/>; ADR-0009). The time zone is the one derive stored. The paragraph
    /// on brief visits is its last, and is there only when a status is listed (<see cref="AppendBriefVisitsExplained"/>).
    /// </summary>
    private static void AppendMethodNote(StringBuilder report, DataQualityRow quality, BriefVisitsInTheReport briefVisits, IReadOnlyList<string> baselineSprintIds)
    {
        var (briefVisitsChecked, leftOutOfTimeInStatus, leftOutOfCycleTime, _) = briefVisits;
        report.Append("\n## Method\n\n")
            .Append("- Durations are in business days: days that are neither a weekend nor a company holiday, each counted in full (24 hours) in the team's time zone (").Append(quality.TimeZone).Append("). Calendar days are shown alongside: elapsed time divided by 24 hours.\n")
            .Append("- Cycle time runs from an issue's first entry into a work status to its last entry into a done status, for delivered issues only. It belongs to the sprint in which the issue was delivered.")

            // Under exclude for cycle time not every delivered issue that entered a work status has one (owner decision D85).
            .Append(leftOutOfCycleTime ? " A delivered issue whose cycle starts with a brief visit has no cycle time (see the paragraph on brief visits below).\n" : "\n")
            .Append("- The median is the middle value, or the mean of the two middle values. The P85 is the smallest value with at least 85% of the values at or below it.\n")
            .Append("- Time in status includes delivered and unfinished issues in statuses before done, clipped to the sprint window and each issue's membership intervals. An issue counts toward a status only if it spent more than zero business days there. Total business days sum that time across all contributing issues, including repeated visits")

            // Under exclude a repeated visit that is brief is not in the total, so the sentence says so (owner decision D84).
            .Append(leftOutOfTimeInStatus ? " and leaving out brief visits to a status listed for them (see the paragraph on brief visits below)" : "")
            .Append("; this is accumulated issue time, not effort or the sprint's elapsed duration.\n")
            .Append(NoPersonIsNamed);

        // Said only when there is a baseline: without one the report has no baseline column to explain.
        if (baselineSprintIds.Count > 0)
        {
            report.Append("- The baseline columns pool every issue of the baseline sprints, a list fixed in the configuration (sprints ").AppendJoin(", ", baselineSprintIds)
                .Append("), each a completed sprint")

                // Under exclude for either metric the pool is of what remains, as the sprint's own figures are (owner
                // decisions D83 to D85: a treatment applies to the baseline sprints too).
                .Append(leftOutOfTimeInStatus || leftOutOfCycleTime ? ", with brief visits left out as they are in this report's own figures (see the paragraph on brief visits below). " : ". ")
                .Append("A baseline figure reads \"none\" when no issue of the baseline sprints is in the row.\n");
        }

        report.Append("- An interval that is still open (an issue still in a status, a sprint not yet completed) ends at the as-of time below.\n")
            .Append("- Work that has since been removed from Jira stays in the figures until the next backfill.\n");
        if (briefVisitsChecked)
        {
            AppendBriefVisitsExplained(report, briefVisits);
        }
    }

    /// <summary>
    /// What the report was told about brief visits by the record of the derived data and by the views, for the
    /// method note: whether a status is listed, whether brief visits were left out of time in status and of
    /// cycle time (GLOSSARY: Treatment), and whether the footer has its cycle time line, which it has when a
    /// listed status has the work role.
    /// </summary>
    private readonly record struct BriefVisitsInTheReport(bool Checked, bool LeftOutOfTimeInStatus, bool LeftOutOfCycleTime, bool HasCycleTimeLine);

    /// <summary>
    /// The method note's paragraph on brief visits (GLOSSARY: Brief visit, Treatment; owner decisions D60,
    /// D61 and D83 to D89), written only when a status is listed. It says what a brief visit is, what the
    /// footer's lines count, what is done with brief visits, what a count reads in place of a number, which
    /// statuses have a line, and when each rule was added.
    /// While both metrics count brief visits the paragraph is what it was before a treatment could be chosen,
    /// plus the sentences on the footer's cycle time line when the footer has it
    /// (<see cref="AppendCycleTimeLineExplained"/>). When either metric leaves them out, the sentence that
    /// brief visits are counted and nothing more gives way to <see cref="AppendTreatmentExplained"/>, and the
    /// paragraph ends by saying that leaving out was added on 2026-11-16, after results had been seen (D89).
    /// With brief visits left out of time in status (D84, D93), two more sentences have another
    /// wording, because each would be untrue: which row the count is measured against (the one before
    /// anything was left out), and that a status whose every issue was
    /// left out has a line and no row. The paragraph then also says that a listed status's line carries a
    /// second number, the issues left out of the row. A count of nothing is printed as 0.
    /// </summary>
    private static void AppendBriefVisitsExplained(StringBuilder report, BriefVisitsInTheReport briefVisits)
    {
        var (_, leftOutOfTimeInStatus, leftOutOfCycleTime, hasCycleTimeLine) = briefVisits;
        report.Append("- A brief visit is one unbroken stay in a status that ended and was shorter than the status's threshold.")
            .Append(" It is measured in clock time over the issue's whole history: weekends and holidays count, and the stay is not clipped to the sprint.")
            .Append(leftOutOfTimeInStatus
                ? " For each status the configuration file lists (briefVisitThresholds), the footer gives how many of the issues that were in the status's time in status row before anything was left out had a brief visit during the time the row counts."
                : " For each status the configuration file lists (briefVisitThresholds), the footer gives how many of the issues in the status's time in status row had a brief visit during the time the row counts.");
        if (leftOutOfTimeInStatus || leftOutOfCycleTime)
        {
            AppendTreatmentExplained(report, leftOutOfTimeInStatus, leftOutOfCycleTime);
        }
        else
        {
            report.Append(" Brief visits are counted and nothing more: no duration was excluded or corrected because of one, and every other figure is what it would be without the count.");
        }

        report.Append(" A short median in the time in status table does not show how many issues had a brief visit.")
            .Append(" A count of nothing reads 0.");

        // The second number of a listed status's line is there only when brief visits are left out of time in status.
        if (leftOutOfTimeInStatus)
        {
            report.Append(" A listed status's line goes on to a second number: how many of the issues with a brief visit had no other business time in the status and so are not in the row's count.")
                .Append(" It reads 0 when nobody was left out.");
        }

        report.Append(leftOutOfTimeInStatus
            ? " A listed status that had no row in the time in status table before anything was left out has no line; one whose every issue was left out has a line and no row."
            : " A listed status with no row in the time in status table has no line.");
        if (hasCycleTimeLine)
        {
            AppendCycleTimeLineExplained(report, leftOutOfCycleTime);
        }

        report.Append(" This rule was added on 2026-11-12, after the first run on real data: the thresholds were chosen with knowledge of results, and the counts describe data quality and are not a success criterion.");
        if (leftOutOfTimeInStatus || leftOutOfCycleTime)
        {
            report.Append(" Leaving brief visits out was added on 2026-11-16, after results had been seen, and it changes how ")
                .Append(leftOutOfTimeInStatus && leftOutOfCycleTime ? "time in status and cycle time are" : leftOutOfTimeInStatus ? "time in status is" : "cycle time is")
                .Append(" measured.");
        }

        report.Append('\n');
    }

    /// <summary>
    /// The sentences of the paragraph on brief visits that are there only when brief visits are left out of a
    /// metric (GLOSSARY: Treatment), in place of the sentence that they are counted and nothing more: the
    /// treatment in force for each of the two metrics, what was left out (owner decisions D84 and D85), why,
    /// and what leaving out does not do. Nothing here depends on the sprint.
    /// The reason given for a cycle is that it starts when the board was updated and not when the work
    /// started (owner decision D107). That usually makes it too short; a move into a work status and straight
    /// back out before the work began (D91) makes it too long, so the report does not say too short alone.
    /// </summary>
    private static void AppendTreatmentExplained(StringBuilder report, bool leftOutOfTimeInStatus, bool leftOutOfCycleTime)
    {
        report.Append(" What is done with brief visits is set for time in status and for cycle time separately (briefVisitTreatment in the configuration file). In this report they are ")
            .Append(leftOutOfTimeInStatus && leftOutOfCycleTime ? "left out of time in status and of cycle time"
                : leftOutOfTimeInStatus ? "left out of time in status and counted for cycle time"
                : "counted for time in status and left out of cycle time")
            .Append('.');
        if (leftOutOfTimeInStatus)
        {
            report.Append(" The time of every brief visit to a listed status is left out of the issue's time in that status, and an issue left with no business time in the status is not in its row: the row's count, median and total, and the baseline median, are of what remains.");
        }

        if (leftOutOfCycleTime)
        {
            report.Append(" A delivered issue whose cycle starts with a brief visit has no cycle time. It is still delivered: the delivered count does not change, and the cycle time table's counts, medians and P85s, and the baseline's, are of the cycles that remain.");
        }

        report.Append(" The reason: a stay shorter than the threshold is too short to be the work, and its usual cause is an issue moved through several statuses at once after the work was done, so its recorded length says when the board was updated and not how long the work took.");
        if (leftOutOfCycleTime)
        {
            report.Append(" A cycle that starts with such a stay starts when the board was updated, not when the work began.");
        }

        report.Append(" Leaving out is not a correction: the time the work took is still recorded under the earlier status, the adjusted figures describe the issues that were moved on time, which may not be typical, and no length was estimated or replaced.")
            .Append(" No other figure was changed because of a brief visit.");
    }

    /// <summary>
    /// The paragraph's sentences on the footer's cycle time line (owner decisions D87 and D100), written only
    /// when the footer has the line: what the line counts, whether the issues it counts are in the cycle time
    /// figures, that a number of nothing reads 0, and that the line was added on 2026-11-16,
    /// so that the date the paragraph gives next, for the rule on brief visits, is not read as the line's.
    /// The sentences are there under either treatment, and the date is the day the line was decided (D87),
    /// as the date given for the rule on brief visits is the day that rule was decided (owner decision D109).
    /// </summary>
    private static void AppendCycleTimeLineExplained(StringBuilder report, bool leftOutOfCycleTime)
    {
        report.Append(" The footer's last line gives how many of the sprint's delivered issues have a cycle that starts with a brief visit: the stay that begins where the cycle starts is one.")
            .Append(leftOutOfCycleTime ? " Those issues have no cycle time." : " Those issues are in the cycle time figures.")
            .Append(" A number of nothing reads 0.");

        // The sentence that follows these in the paragraph dates the rule on brief visits, which is older.
        report.Append(" This line was added on 2026-11-16, after results had been seen.");
    }

    /// <summary>
    /// The method note's line on people (ADR-0009), the same in every report. A sprint or status name is
    /// Jira's text and is printed as typed; no person's name is expected in one, and the line is not
    /// qualified for it (owner decision D116).
    /// </summary>
    private const string NoPersonIsNamed = "- No person is named in this report, and no figure in it is grouped by person. Person fields are hashed before they are stored.\n";

    /// <summary>
    /// The data-quality footer, up to its brief visit lines (<see cref="AppendBriefVisits"/>). Its two counts
    /// here cover the whole store, not the sprint: an issue delivered between sprints belongs to no sprint.
    /// They are counts only: no issue is named.
    /// </summary>
    private static void AppendFooter(StringBuilder report, DataQualityRow quality)
    {
        // In the zone derive counted business days in, which is the one the note names.
        var asOf = TimeZoneInfo.ConvertTime(StoredTime.FromStored(quality.AsOf), TimeZoneInfo.FindSystemTimeZoneById(quality.TimeZone));
        report.Append("\n---\n\n")
            .Append("- As-of time: ").Append(asOf.ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture)).Append(" (").Append(quality.TimeZone).Append(")\n")
            .Append("- Issues with changelog anomalies, in the whole store: ").Append(Count(quality.AnomalyIssueCount, "data_quality")).Append('\n')
            .Append("- Issues delivered between sprints, in the whole store: ").Append(Count(quality.DeliveredBetweenSprintsCount, "data_quality")).Append('\n');
    }

    /// <summary>
    /// The footer's brief visit lines (GLOSSARY: Brief visit; owner decision D61), after its other lines: one
    /// per row of the view, so one per listed status that has a row in the sprint's time in status table, in
    /// board order; when brief visits are left out of time in status, one per listed status that had a row
    /// before anything was left out (owner decision D93). A line names the status and states its threshold.
    /// With <paramref name="leftOutOfTimeInStatus"/> a line goes on to say that those visits are left out of
    /// the status's row, and how many of the issues had no other business time in the status and so are not in the
    /// row's count (GLOSSARY: Treatment; owner decisions D84, D86). A status whose every issue was left out has
    /// a line and no row in the table (D98).
    /// </summary>
    private static void AppendBriefVisits(StringBuilder report, bool leftOutOfTimeInStatus, IReadOnlyList<BriefVisitsRow> rows)
    {
        foreach (var row in rows)
        {
            var threshold = $"{Minutes(row.ThresholdMinutes)} {(row.ThresholdMinutes == 1 ? "minute" : "minutes")}";
            const string View = "brief_visits_per_sprint";
            var issues = Given(row.BriefVisitIssueCount, View);
            report.Append("- ").Append(Markdown.Text(row.StatusName)).Append(": ")
                .Append(issues.ToString(CultureInfo.InvariantCulture)).Append(issues == 1 ? " issue" : " issues").Append(" had a visit shorter than ").Append(threshold);
            if (leftOutOfTimeInStatus)
            {
                report.Append("; those visits are left out of the status's time in status row, and issues that had no other business time in the status and so are not in the row's count: ")
                    .Append(Count(row.LeftOutIssueCount, View));
            }

            report.Append('\n');
        }
    }

    /// <summary>
    /// The footer's cycle time line (GLOSSARY: Brief visit; owner decisions D87 and D100), directly after its
    /// brief visit lines: how many of the sprint's delivered issues have a cycle that starts with a brief
    /// visit, and that they are in the cycle time figures or, with <paramref name="leftOutOfCycleTime"/>, that
    /// they have no cycle time (D85). The number is the same either way. The view has a row for the sprint only when a listed
    /// status has the work role, and without a row there is no line.
    /// </summary>
    private static void AppendCyclesThatStartWithBriefVisit(StringBuilder report, bool leftOutOfCycleTime, IReadOnlyList<CycleStartsRow> rows)
    {
        foreach (var row in rows)
        {
            report.Append("- Delivered issues whose cycle starts with a brief visit, which ")
                .Append(leftOutOfCycleTime ? "have no cycle time" : "are in the cycle time figures").Append(": ")
                .Append(Count(row.IssueCount, "cycle_starts_with_brief_visit_per_sprint")).Append('\n');
        }
    }

    /// <summary>
    /// A threshold in minutes as the footer writes it: the shortest digits that identify the number, as it was
    /// written in the configuration file for a threshold of a few decimals (5, 0.5, 0.69), and always in plain
    /// decimal digits. The round-trip format alone turns to an exponent below 0.0001 (1E-05), which a reader of
    /// a report should not have to decode; its digits are kept and only the notation changes.
    /// </summary>
    private static string Minutes(double minutes)
    {
        var shortest = minutes.ToString("R", CultureInfo.InvariantCulture);
        return shortest.Contains('E', StringComparison.Ordinal)
            ? decimal.Parse(shortest, NumberStyles.Float, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)
            : shortest;
    }

    /// <summary>
    /// The head of a table. Every table of the report has this layout: what a row is about in the first
    /// column, and figures in the others, aligned right.
    /// </summary>
    private static void AppendTableHead(StringBuilder report, params ReadOnlySpan<string> columns)
    {
        AppendTableRow(report, columns);
        report.Append("| ---");
        for (var column = 1; column < columns.Length; column++)
        {
            report.Append(" | ---:");
        }

        report.Append(" |\n");
    }

    /// <summary>One row of a table. A cell can hold Jira's text (a status name), so every cell is written as text (<see cref="Markdown.Text"/>).</summary>
    private static void AppendTableRow(StringBuilder report, params ReadOnlySpan<string> cells) =>
        Markdown.AppendRow(report, cells.ToArray().Select(Markdown.Text));

    /// <summary>
    /// A figure the metric view <paramref name="view"/> gives in every row it has: a count of nothing is 0, and
    /// no figure is withheld (ADR-0009). A row without one is a fault in a view, or a view changed by hand,
    /// and stops the report before anything is written: read as nothing, it would print as 0 or 0.0, a
    /// figure the store does not hold. Every count and every duration of the report passes through here, and
    /// every figure of the summary's sprint (<see cref="SprintSummary"/>); a baseline cell does not
    /// (<see cref="BaselineDays"/>).
    /// </summary>
    internal static T Given<T>(T? figure, string view)
        where T : struct =>
        figure ?? throw new UserFacingException(
            $"The metric view {view} has a row without a figure the report needs, so no report was written. Run derive, which rebuilds the views. If the report is refused again, the fault is in the tool.");

    /// <summary>A number of issues, which the view must give (<see cref="Given"/>).</summary>
    private static string Count(long? issues, string view) => Given(issues, view).ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// A point bucket's label: the estimate in full (3, 0.5, 2.001), so two buckets the view keeps apart
    /// never print alike. The round-trip format gives the shortest text that identifies the number.
    /// </summary>
    private static string BucketLabel(double? pointBucket) =>
        pointBucket?.ToString("R", CultureInfo.InvariantCulture) ?? "unestimated";

    /// <summary>A duration in days to one decimal place, e.g. 2.5. Every figure in days is written by this, the summary's too.</summary>
    internal static string Days(double days) => days.ToString("F1", CultureInfo.InvariantCulture);

    /// <summary>A duration in days that the view must give (<see cref="Given"/>).</summary>
    private static string Days(double? days, string view) => Days(Given(days, view));

    /// <summary>
    /// A baseline cell: the figure, or <see cref="NoBaseline"/> for a row the baseline view does not have (no
    /// issue of a baseline sprint is in this bucket or status).
    /// </summary>
    private static string BaselineDays(double? days) => days is { } figure ? Days(figure) : NoBaseline;

    /// <summary>A stored time as a date in the team's zone, e.g. 2026-01-05.</summary>
    private static string LocalDate(string storedUtc, TimeZoneInfo teamTimeZone)
    {
        var instant = StoredTime.FromStored(storedUtc);
        return TimeZoneInfo.ConvertTime(instant, teamTimeZone).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    private sealed class TimeInStatusRow
    {
        public string StatusName { get; init; } = "";
        /// <summary>1 when the row's status is listed for brief visits and brief visits are left out of time in status; 0 otherwise.</summary>
        public long Adjusted { get; init; }
        /// <summary>Null only by a fault: the view gives the three figures in every row (<see cref="Given"/>).</summary>
        public long? IssueCount { get; init; }
        public double? MedianBusinessDays { get; init; }
        public double? TotalBusinessDays { get; init; }
        /// <summary>Null when the baseline has no row for the status.</summary>
        public double? BaselineMedianBusinessDays { get; init; }
    }

    private sealed class PullRequestsWithoutReviewRow
    {
        public string HostScope { get; init; } = "";
        /// <summary>One of <c>PullRequestCoverageStates</c>: what the counts rest on.</summary>
        public string Coverage { get; init; } = "";
        /// <summary>Each count is null when the view gives none: the row does not rest on a full read and the store holds no such pull request.</summary>
        public long? Waiting { get; init; }
        public long? ClosedWithoutReview { get; init; }
        public long? NoActivity { get; init; }
        public long? AutomationOnly { get; init; }
        /// <summary>Null also for a host that has no Ops group set apart.</summary>
        public long? OpsOnly { get; init; }
        public long? Unclassifiable { get; init; }
        public long? HistoryNotRead { get; init; }
    }

    private sealed class PullRequestTimingRow
    {
        public string Measure { get; init; } = "";
        /// <summary>1 for the view's row of waits counted in no sprint, 0 for the reported sprint's row.</summary>
        public long InNoSprint { get; init; }
        /// <summary>A host of <c>PullRequestHosts</c>, or the combined scope.</summary>
        public string HostScope { get; init; } = "";
        /// <summary>One of <c>PullRequestCoverageStates</c>: what the count rests on.</summary>
        public string Coverage { get; init; } = "";
        /// <summary>Null when the view gives no count: the row's coverage is not a full read and the store holds no wait for it.</summary>
        public long? SampleCount { get; init; }
        /// <summary>Null when no pull request has a wait for the measure in the sprint.</summary>
        public double? MedianElapsedDays { get; init; }
        public double? P85ElapsedDays { get; init; }
        public double? MedianBusinessDays { get; init; }
        public double? P85BusinessDays { get; init; }
    }

    private sealed class FirstCommitEvidenceRow
    {
        /// <summary>1 for the view's row of the issues delivered between sprints, in the whole store; 0 for the reported sprint's row.</summary>
        public long InNoSprint { get; init; }
        public string Population { get; init; } = "";
        public string Coverage { get; init; } = "";
        public long? IssueCount { get; init; }
        public long? AttributedIssueCount { get; init; }
        public long? OpenedByDeliveryIssueCount { get; init; }
        public long? FirstCommitIssueCount { get; init; }
        public long? CommitPredatesCreationIssueCount { get; init; }
        public long? CommitAfterDeliveryIssueCount { get; init; }
        public long? WorkObservedIssueCount { get; init; }
        public long? PairCount { get; init; }
        public double? MedianOffsetHours { get; init; }
        /// <summary>The pairs by the side of the first entry the first commit time lies on. Null as <see cref="PairCount"/> is, and where the row does not rest on a full read and the store holds no such pair.</summary>
        public long? CommitBeforeEntryCount { get; init; }
        public long? CommitAtEntryCount { get; init; }
        public long? CommitAfterEntryCount { get; init; }
        /// <summary>"partial" while the commits Jira lists were not read for every issue, whatever <see cref="Coverage"/> says of the hosts and of the pull request links.</summary>
        public string CommitLinkCoverage { get; init; } = "";
        /// <summary>What the search for the commits Jira lists for an issue came to, as numbers of issues, and how many issues have such a commit in a pull request of their own. Null where the row does not rest on a full read and the store holds none.</summary>
        public long? SingleCandidateIssueCount { get; init; }
        public long? MultipleCandidatesIssueCount { get; init; }
        public long? NoCandidateIssueCount { get; init; }
        public long? CandidateLookupIncompleteIssueCount { get; init; }
        public long? CandidateCorroboratesIssueCount { get; init; }
        /// <summary>How many issues with a commit found in one or several pull requests were found by a search that was not of everything, so that more pull requests may hold it.</summary>
        public long? MoreCandidatesPossibleIssueCount { get; init; }
        /// <summary>How many issues have no first commit time, and how many of them for each reason. Each such issue is in exactly one of the counts after the first. Null as the other counts are; <see cref="NoMatchSearchIncompleteIssueCount"/> is always a number.</summary>
        public long? NoFirstCommitIssueCount { get; init; }
        public long? NoMatchIssueCount { get; init; }
        public long? NoMatchSearchIncompleteIssueCount { get; init; }
        public long? OutsideScopeIssueCount { get; init; }
        public long? CandidateOnlyIssueCount { get; init; }
        public long? ConflictingAttributionIssueCount { get; init; }
        public long? PostDeliveryOnlyIssueCount { get; init; }
        public long? AmbiguousFirstPrIssueCount { get; init; }
        public long? MissingHistoryIssueCount { get; init; }
        public long? UnusableDateIssueCount { get; init; }
        /// <summary>How many issues without a first commit time could be under another of the first four reasons with the commits Jira lists for them held: always a number.</summary>
        public long? CommitsCouldChangeReasonIssueCount { get; init; }
        /// <summary>How many issues a pull request names by each route, and by any of them. The routes overlap, so the last is not the sum of the others. Null as the other counts are.</summary>
        public long? KeyInBranchIssueCount { get; init; }
        public long? KeyInTitleIssueCount { get; init; }
        public long? JiraLinkIssueCount { get; init; }
        public long? AnyRouteIssueCount { get; init; }
    }

    private sealed class FirstCommitSourceRow
    {
        /// <summary>1 for the view's row of the issues delivered between sprints; 0 for the reported sprint's row.</summary>
        public long InNoSprint { get; init; }
        /// <summary>A pull request host (<c>PullRequestHosts</c>) or one of <c>FirstCommitSources</c>.</summary>
        public string Source { get; init; } = "";
        /// <summary>What the rows of the sprint rest on of the source: one of <c>PullRequestCoverageStates</c>' four for a host, or <c>FirstCommitSourceStates.FromAStartDate</c>; for what Jira lists, read or partial by the rows' own issues.</summary>
        public string State { get; init; } = "";
        /// <summary>What the store holds of the source as a whole, the same for every sprint: one of <c>PullRequestCoverageStates</c>' four.</summary>
        public string SourceState { get; init; } = "";
        /// <summary>For what Jira lists: how many issues of the rows hold it only through a read that failed and kept what the store held (owner decisions D154 and D156); 0 for a host.</summary>
        public long KeptIssueCount { get; init; }
    }

    private sealed class DataQualityRow
    {
        public string AsOf { get; init; } = "";
        public string TimeZone { get; init; } = "";
        /// <summary>Null only by a fault: the view gives both counts, a count of nothing as 0 (<see cref="Given"/>).</summary>
        public long? AnomalyIssueCount { get; init; }
        public long? DeliveredBetweenSprintsCount { get; init; }
    }

    private sealed class BriefVisitsRow
    {
        public string StatusName { get; init; } = "";
        public double ThresholdMinutes { get; init; }
        /// <summary>Null only by a fault: the view gives the count in every row, a count of nothing as 0 (<see cref="Given"/>).</summary>
        public long? BriefVisitIssueCount { get; init; }
        /// <summary>Read only when brief visits are left out of time in status: the view gives no number otherwise, and then gives it in every row.</summary>
        public long? LeftOutIssueCount { get; init; }
    }

    private sealed class CycleStartsRow
    {
        /// <summary>Null only by a fault (<see cref="Given"/>).</summary>
        public long? IssueCount { get; init; }
    }

    private sealed class DeliveredRow
    {
        public string SprintName { get; init; } = "";
        public string Started { get; init; } = "";
        public string? Ended { get; init; }
        public string? PlannedEnd { get; init; }
        /// <summary>Null only by a fault: the view gives the count for every sprint, 0 when nothing was delivered (<see cref="Given"/>).</summary>
        public long? DeliveredCount { get; init; }
    }

    private sealed class CycleTimeRow
    {
        public double? PointBucket { get; init; }
        /// <summary>Null only by a fault: the view gives the count and the four figures in every row (<see cref="Given"/>).</summary>
        public long? IssueCount { get; init; }
        public double? MedianBusinessDays { get; init; }
        public double? P85BusinessDays { get; init; }
        public double? MedianCalendarDays { get; init; }
        public double? P85CalendarDays { get; init; }
        /// <summary>Null when the baseline has no row for the bucket.</summary>
        public double? BaselineMedianBusinessDays { get; init; }
        public double? BaselineP85BusinessDays { get; init; }
    }
}
