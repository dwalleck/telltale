using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.HarnessSteps;
using static Telltale.Pipeline.Tests.Harness.Scenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The one-table summary written beside each sprint report (owner decisions D164 to D167): the sprint's name,
/// then one row per status with the work role, in board order, and a row for cycle time over all point buckets,
/// with the median and the P85 in business days and, with baseline sprints, each figure's difference from the
/// baseline as a signed whole percent. Nothing else.
/// Sprint 41 runs from Monday 5 January 2026, 09:00, to Monday the 19th, 10:00, and sprint 42 from Monday the
/// 19th, 10:30, to Monday 2 February, 09:30. The work statuses are Development, Review and QE.
/// </summary>
public class SprintSummaryTests
{
    private const string HeadWithoutBaseline =
        "| Status | Median business days | P85 business days |\n"
        + "| --- | --- | --- |\n";

    private const string HeadWithBaseline =
        "| Status | Median business days | Median vs baseline | P85 business days | P85 vs baseline |\n"
        + "| --- | --- | --- | --- | --- |\n";

    [Test]
    public async Task Beside_the_report_run_writes_a_summary_of_each_work_status_in_board_order_and_of_cycle_time_over_all_buckets()
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Development 1, 2, 3, 4: the median is the mean of 2 and 3, and the P85 the fourth of four. Review 1,
        // 1, 2, 3 and QE 1, 1, 1, 2 likewise. The cycle times are 3 and 5 in bucket 3 and 6 and 8 in bucket 5;
        // over all buckets the median is 5.5, which neither bucket has.
        await Assert.That(await pipeline.ReadSummaryAsync(41)).IsEqualTo(
            "# Fake Sprint 41\n\n"
            + HeadWithoutBaseline
            + "| Fake Development | 2.5 | 4.0 |\n"
            + "| Fake Review | 1.5 | 3.0 |\n"
            + "| Fake QE | 1.0 | 2.0 |\n"
            + "| Cycle time | 5.5 | 8.0 |\n");
        await Assert.That(await pipeline.ReadReportAsync(41)).Contains(ReportText.CycleTimeHeader + "| 3 | 2 | 4.0 | 5.0 | ");
    }

    [Test]
    public async Task Report_and_run_say_where_they_wrote_the_report_and_its_summary()
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);
        var (reportPath, summaryPath) = PathsOf(pipeline, 41);
        var wrote = $"Wrote {reportPath}\nWrote {summaryPath}\n";

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var ran = pipeline.Out.ToString().ReplaceLineEndings("\n");
        pipeline.Out.GetStringBuilder().Clear();
        await pipeline.RunAllAsync(["report", "--sprint", "41"]);

        await Assert.That(ran).IsEqualTo(wrote);
        await Assert.That(pipeline.Out.ToString().ReplaceLineEndings("\n")).IsEqualTo(wrote);
    }

    [Test]
    public async Task With_baseline_sprints_each_figure_has_its_difference_from_the_baseline_as_a_signed_whole_percent()
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);
        AddSprint42OfFourIssues(pipeline.Jira);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");

        await pipeline.RunAllAsync(["run", "--sprint", "42"]);

        // The baseline is sprint 41 alone: Development 2.5 and 4.0, Review 1.5 and 3.0, QE 1.0 and 2.0, cycle
        // time 5.5 and 8.0. Sprint 42: Development 2, 3, 3, 4; Review 1, 1, 1.4, 3.6; QE 1, 1, 1, 1.5; cycle
        // times 5, 5, 6.6, 6.9. So cycle time is 0.3 days, 5.45%, above the baseline's median, and 1.1 days,
        // 13.75%, below its P85.
        await Assert.That(await pipeline.ReadSummaryAsync(42)).IsEqualTo(
            "# Fake Sprint 42\n\n"
            + HeadWithBaseline
            + "| Fake Development | 3.0 | +20% | 4.0 | 0% |\n"
            + "| Fake Review | 1.2 | -20% | 3.6 | +20% |\n"
            + "| Fake QE | 1.0 | 0% | 1.5 | -25% |\n"
            + "| Cycle time | 5.8 | +5% | 6.9 | -14% |\n");
    }

    [Test]
    [Arguments(176_256, 169_344, "2.0", "+4%")] // 2.04 against 1.96 days: both show as 2.0, and the difference is 4.08%.
    [Arguments(354_240, 345_600, "4.1", "+3%")] // 4.1 against 4.0: 2.5% exactly, which rounds away from zero.
    [Arguments(336_960, 345_600, "3.9", "-3%")] // 3.9 against 4.0: -2.5% exactly, likewise.
    [Arguments(346_464, 345_600, "4.0", "0%")] // 4.01 against 4.0: 0.25%.
    [Arguments(344_736, 345_600, "4.0", "0%")] // 3.99 against 4.0: -0.25%.
    public async Task A_difference_is_taken_of_the_unrounded_figures_a_half_rounds_away_from_zero_and_one_that_rounds_to_zero_reads_0_percent(
        int sprintSeconds, int baselineSeconds, string shown, string difference)
    {
        // One issue in each sprint, in Development from its second Monday at 09:00 for the seconds given, then
        // done: no weekend lies between. So Development's median and P85 are the issue's time, and so are cycle
        // time's.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        InDevelopmentFor(pipeline.Jira, 41, "FAKE-1", Local(2026, 1, 12, 9), baselineSeconds);
        InDevelopmentFor(pipeline.Jira, 42, "FAKE-11", Local(2026, 1, 26, 9), sprintSeconds);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");

        await pipeline.RunAllAsync(["run", "--sprint", "42"]);

        await Assert.That(await pipeline.ReadSummaryAsync(42)).IsEqualTo(
            "# Fake Sprint 42\n\n"
            + HeadWithBaseline
            + $"| Fake Development | {shown} | {difference} | {shown} | {difference} |\n"
            + "| Fake Review | none | none | none | none |\n"
            + "| Fake QE | none | none | none | none |\n"
            + $"| Cycle time | {shown} | {difference} | {shown} | {difference} |\n");
    }

    [Test]
    public async Task A_difference_reads_none_when_the_baseline_is_zero_or_has_no_data_and_when_the_sprint_has_none()
    {
        // The baseline, sprint 41: one issue went into Development on Saturday and was done on Sunday, a cycle of
        // no business day and no time in Development; another did a day in Development and is still in Review.
        // None was in QE. Sprint 42: a day in Development, a day in QE, and none in Review.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        Issue(pipeline.Jira, 41, "FAKE-1", points: 3)
            .Moved(Local(2026, 1, 10, 10), Workflow.Development)
            .Moved(Local(2026, 1, 11, 10), Workflow.Done);
        Issue(pipeline.Jira, 41, "FAKE-2", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 7, 9), Workflow.Review);
        Issue(pipeline.Jira, 42, "FAKE-11", points: 3)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 21, 9), Workflow.QE)
            .Moved(Local(2026, 1, 22, 9), Workflow.Done);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "42"]);

        await Assert.That(await pipeline.ReadSummaryAsync(42)).IsEqualTo(
            "# Fake Sprint 42\n\n"
            + HeadWithBaseline
            + "| Fake Development | 1.0 | 0% | 1.0 | 0% |\n"
            + "| Fake Review | none | none | none | none |\n"
            + "| Fake QE | 1.0 | none | 1.0 | none |\n"
            + "| Cycle time | 2.0 | none | 2.0 | none |\n");
        await Assert.That(await QueryAsync(pipeline, "SELECT median_business_days, p85_business_days FROM baseline_cycle_time_all_buckets;")).IsEqualTo(
            "| median_business_days | p85_business_days |\n| --- | --- |\n| 0 | 0 |\n");
    }

    [Test]
    public async Task The_cycle_time_difference_reads_none_when_no_baseline_sprint_has_a_cycle_time()
    {
        // The baseline, sprint 41, has an issue still in Development and none delivered. Sprint 42 delivered one
        // issue after a day in Development.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        StillInDevelopment(pipeline.Jira, 41, "FAKE-1", assignee: null);
        Delivered(pipeline.Jira, 42, "FAKE-11", points: 3, assignee: null, days: 1);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");

        await pipeline.RunAllAsync(["run", "--sprint", "42"]);

        // Development's baseline is the issue still in it: nine business days and an hour.
        var summary = await pipeline.ReadSummaryAsync(42);
        await Assert.That(summary).EndsWith("\n| Cycle time | 1.0 | none | 1.0 | none |\n");
        await Assert.That(summary).Contains("\n| Fake Development | 1.0 | -89% | 1.0 | -89% |\n");
    }

    [Test]
    public async Task A_work_status_no_issue_passed_through_in_the_sprint_has_a_row_that_reads_none()
    {
        // Two issues, one through Development and Review, the other through Development alone: none was in QE.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        Issue(pipeline.Jira, 41, "FAKE-1", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 7, 9), Workflow.Review)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);
        Issue(pipeline.Jira, 41, "FAKE-2", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Development 1 and 3: the median is 2, and the P85 the second of two.
        await Assert.That(await pipeline.ReadSummaryAsync(41)).IsEqualTo(
            "# Fake Sprint 41\n\n"
            + HeadWithoutBaseline
            + "| Fake Development | 2.0 | 3.0 |\n"
            + "| Fake Review | 2.0 | 2.0 |\n"
            + "| Fake QE | none | none |\n"
            + "| Cycle time | 3.0 | 3.0 |\n");
    }

    [Test]
    public async Task A_sprint_with_no_delivered_issue_has_a_cycle_time_row_that_reads_none()
    {
        // One issue, in Development from the first Tuesday at 09:00 to the sprint's end on Monday the 19th at
        // 10:00: nine business days and an hour.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        StillInDevelopment(pipeline.Jira, 41, "FAKE-1", assignee: null);

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        await Assert.That(await pipeline.ReadSummaryAsync(41)).IsEqualTo(
            "# Fake Sprint 41\n\n"
            + HeadWithoutBaseline
            + "| Fake Development | 9.0 | 9.0 |\n"
            + "| Fake Review | none | none |\n"
            + "| Fake QE | none | none |\n"
            + "| Cycle time | none | none |\n");
    }

    [Test]
    [Arguments("count", "count", "| Fake Development | 3.0 | 4.0 |", "| Cycle time | 4.0 | 6.0 |")]
    [Arguments("exclude", "count", "| Fake Development | 3.5 | 4.0 |", "| Cycle time | 4.0 | 6.0 |")]
    [Arguments("count", "exclude", "| Fake Development | 3.0 | 4.0 |", "| Cycle time | 5.0 | 6.0 |")]
    [Arguments("exclude", "exclude", "| Fake Development | 3.5 | 4.0 |", "| Cycle time | 5.0 | 6.0 |")]
    public async Task The_summary_takes_its_figures_under_the_treatment_the_store_was_derived_with(string timeInStatus, string cycleTime, string developmentRow, string cycleTimeRow)
    {
        // A caught-up issue: twenty seconds in Development start a cycle of two days. Two more did three and
        // four days in Development. Development is listed for brief visits of under five minutes.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        CaughtUp(pipeline.Jira, "FAKE-1", assignee: null);
        Issue(pipeline.Jira, 41, "FAKE-2", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Review)
            .Moved(Local(2026, 1, 12, 9), Workflow.Done);
        Issue(pipeline.Jira, 41, "FAKE-3", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 12, 9), Workflow.Review)
            .Moved(Local(2026, 1, 13, 9), Workflow.QE)
            .Moved(Local(2026, 1, 14, 9), Workflow.Done);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = timeInStatus, ["cycleTime"] = cycleTime };

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Counted, Development is 20 seconds, 3 and 4 days, and the cycles 2, 4 and 6 days. Left out of time in
        // status, Development is 3 and 4; left out of cycle time, the cycles are 4 and 6. Review is 2 days less
        // twenty seconds, 1 and 1, and QE 1, under every treatment.
        await Assert.That(await pipeline.ReadSummaryAsync(41)).IsEqualTo(
            "# Fake Sprint 41\n\n"
            + HeadWithoutBaseline
            + developmentRow + "\n"
            + "| Fake Review | 1.0 | 2.0 |\n"
            + "| Fake QE | 1.0 | 1.0 |\n"
            + cycleTimeRow + "\n");
    }

    [Test]
    [Arguments("count")]
    [Arguments("exclude")]
    public async Task The_summarys_figures_are_those_of_the_full_report_for_the_same_sprint_and_treatment(string treatment)
    {
        // Every delivered issue has 3 points, so the report's one bucket is all of the sprint's cycle times. The
        // caught-up issue starts its cycle with a brief visit to Development, and the fifth is still in Review.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        CaughtUp(pipeline.Jira, "FAKE-1", assignee: null).Estimated(3);
        Issue(pipeline.Jira, 41, "FAKE-2", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 7, 9), Workflow.Review)
            .Moved(Local(2026, 1, 9, 9), Workflow.QE)
            .Moved(Local(2026, 1, 12, 9), Workflow.Done);
        Issue(pipeline.Jira, 41, "FAKE-3", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Review)
            .Moved(Local(2026, 1, 9, 9), Workflow.QE)
            .Moved(Local(2026, 1, 13, 9), Workflow.Done);
        Issue(pipeline.Jira, 41, "FAKE-4", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 12, 9), Workflow.Review)
            .Moved(Local(2026, 1, 13, 9), Workflow.QE)
            .Moved(Local(2026, 1, 14, 9), Workflow.Done);
        Issue(pipeline.Jira, 41, "FAKE-5", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Review);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = treatment, ["cycleTime"] = treatment };

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var report = await pipeline.ReadReportAsync(41);
        var summary = await pipeline.ReadSummaryAsync(41);

        // Each work status's median is the report's, and so are the median and the P85 of cycle time.
        string[] statuses = ["Fake Development", "Fake Review", "Fake QE"];
        var compared = statuses.Select(status => (Summary: CellsOf(summary, status)[1], Report: CellsOf(report, status)[2])).ToList();
        var bucket = CellsOf(report, "3");
        var cycleTime = CellsOf(summary, "Cycle time");
        compared.Add((cycleTime[1], bucket[2]));
        compared.Add((cycleTime[2], bucket[3]));
        await Assert.That(compared.Where(pair => pair.Summary != pair.Report)).IsEmpty();

        // The comparison is of figures that are there, and the treatment acted: four cycle times counted, three
        // once the caught-up issue's is left out.
        await Assert.That(compared.Select(pair => pair.Summary)).DoesNotContain("none");
        await Assert.That(bucket[1]).IsEqualTo(treatment == "count" ? "4" : "3");
    }

    [Test]
    public async Task The_cycle_time_over_all_buckets_leaves_the_figures_of_each_bucket_and_of_the_baseline_by_bucket_as_they_were()
    {
        // Owner decision D166: the figure over all buckets is a summary figure, and every bucket keeps its own.
        // Sprint 41, its own baseline: cycles of 2 and 4 days with 3 points, and of 1 and 3 days unestimated. The
        // 4-day cycle ends after a weekend: six calendar days.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        Delivered(pipeline.Jira, 41, "FAKE-1", points: 3, assignee: null, days: 2);
        Delivered(pipeline.Jira, 41, "FAKE-2", points: 3, assignee: null, days: 4);
        Delivered(pipeline.Jira, 41, "FAKE-3", points: null, assignee: null, days: 1);
        Delivered(pipeline.Jira, 41, "FAKE-4", points: null, assignee: null, days: 3);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await pipeline.ReadReportAsync(41)).Contains(
            ReportText.CycleTimeHeaderWithBaseline
            + "| 3 | 2 | 3.0 | 4.0 | 4.0 | 6.0 | 3.0 | 4.0 |\n"
            + "| unestimated | 2 | 2.0 | 3.0 | 2.0 | 3.0 | 2.0 | 3.0 |\n");
        await Assert.That(await pipeline.ReadSummaryAsync(41)).EndsWith("\n| Cycle time | 2.5 | 0% | 4.0 | 0% |\n");
    }

    [Test]
    public async Task Query_reads_the_P85_of_each_status_and_the_cycle_time_over_all_buckets_of_each_sprint_and_of_the_baseline()
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);
        AddSprint42OfFourIssues(pipeline.Jira);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");

        await pipeline.RunAllAsync(["run", "--sprint", "42"]);

        // Sprint 42's issues were in New from 10:30 on the Monday to 09:00 on the Tuesday: 0.9375 days each.
        await Assert.That(await QueryAsync(pipeline, "SELECT status_name, ROUND(p85_business_days, 6) AS p85_business_days FROM time_in_status_per_sprint WHERE sprint_id = '42' ORDER BY board_position;")).IsEqualTo(
            "| status_name | p85_business_days |\n| --- | --- |\n"
            + "| Fake New | 0.9375 |\n| Fake Development | 4 |\n| Fake Review | 3.6 |\n| Fake QE | 1.5 |\n");
        await Assert.That(await QueryAsync(pipeline, "SELECT status_name, ROUND(p85_business_days, 6) AS p85_business_days FROM baseline_time_in_status ORDER BY board_position;")).IsEqualTo(
            "| status_name | p85_business_days |\n| --- | --- |\n"
            + "| Fake New | 1 |\n| Fake Development | 4 |\n| Fake Review | 3 |\n| Fake QE | 2 |\n");
        await Assert.That(await QueryAsync(pipeline, "SELECT sprint_id, issue_count, ROUND(median_business_days, 6) AS median_business_days, ROUND(p85_business_days, 6) AS p85_business_days FROM cycle_time_all_buckets_per_sprint ORDER BY sprint_id;")).IsEqualTo(
            "| sprint_id | issue_count | median_business_days | p85_business_days |\n| --- | --- | --- | --- |\n"
            + "| 41 | 4 | 5.5 | 8 |\n| 42 | 4 | 5.8 | 6.9 |\n");
        await Assert.That(await QueryAsync(pipeline, "SELECT ROUND(median_business_days, 6) AS median_business_days, ROUND(p85_business_days, 6) AS p85_business_days FROM baseline_cycle_time_all_buckets;")).IsEqualTo(
            "| median_business_days | p85_business_days |\n| --- | --- |\n| 5.5 | 8 |\n");
    }

    /// <summary>A metric view the summary reads a figure of that the report does not, replaced by one row for sprint 41 that lacks it.</summary>
    public static IEnumerable<(string View, string Definition)> ViewsWithoutAFigureOfTheSummary() =>
    [
        ("time_in_status_per_sprint",
            $"SELECT '41' AS sprint_id, '{Workflow.Development.Id}' AS status_id, 'Fake Development' AS status_name, 4 AS board_position, 4 AS issue_count, 2.0 AS median_business_days, 8.0 AS total_business_days, NULL AS p85_business_days"),
        ("cycle_time_all_buckets_per_sprint",
            "SELECT '41' AS sprint_id, 4 AS issue_count, NULL AS median_business_days, 2.0 AS p85_business_days"),
        ("cycle_time_all_buckets_per_sprint",
            "SELECT '41' AS sprint_id, 4 AS issue_count, 2.0 AS median_business_days, NULL AS p85_business_days"),
    ];

    [Test]
    [MethodDataSource(nameof(ViewsWithoutAFigureOfTheSummary))]
    public async Task When_a_metric_view_has_a_row_without_a_figure_the_summary_needs_neither_the_summary_nor_the_report_is_written(string view, string definition)
    {
        // A figure a view does not give is never printed, not even as "none", which says a sprint has no data:
        // the row says it has. The report is rendered first and would go through, so this shows that neither
        // file is written before both are rendered.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourAssignees(pipeline.Jira);
        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);
        var summary = await pipeline.ReadSummaryAsync(41);
        File.Delete(Path.Combine(pipeline.ReportDirectory, "sprint-41.md"));
        File.Delete(Path.Combine(pipeline.ReportDirectory, "sprint-41-summary.md"));
        await pipeline.ExecuteAsync($"DROP VIEW {view}; CREATE VIEW {view} AS {definition};");
        pipeline.Out.GetStringBuilder().Clear();

        var exit = await pipeline.RunAsync("report", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"The metric view {view} has a row without a figure the sprint's summary needs, so neither the report nor its summary was written. Run derive, which rebuilds the views. If they are refused again, the fault is in the tool.\n");
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(Directory.EnumerateFiles(pipeline.ReportDirectory)).IsEmpty();

        // Derive rebuilds the views, and the summary is the one it was.
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);
        await Assert.That(await pipeline.ReadSummaryAsync(41)).IsEqualTo(summary);
        await Assert.That(summary).Contains("\n| Fake Development | 2.0 | 2.0 |\n").And.Contains("\n| Cycle time | 2.0 | 2.0 |\n");
    }

    [Test]
    public async Task When_the_summary_file_cannot_be_replaced_neither_file_is_written_and_both_earlier_ones_are_kept()
    {
        // An earlier run's summary is read-only, as a file open in a program that locks it would be too, and the
        // next report would leave the baseline columns out. A new report beside the old summary would disagree
        // with it.
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);
        pipeline.Config["baselineSprintIds"] = new JsonArray("41");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var report = await pipeline.ReadReportBytesAsync(41);
        var summary = await pipeline.ReadSummaryAsync(41);
        pipeline.Config["baselineSprintIds"] = new JsonArray();
        await pipeline.RunAllAsync(["derive"]);
        pipeline.Out.GetStringBuilder().Clear();
        pipeline.Error.GetStringBuilder().Clear();
        var (reportPath, summaryPath) = PathsOf(pipeline, 41);
        File.SetAttributes(summaryPath, FileAttributes.ReadOnly);
        try
        {
            var exit = await pipeline.RunAsync("report", "--sprint", "41");

            // Between the two parts of the message are the system's own words for the refusal.
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).StartsWith("A file could not be read or written: ")
                .And.EndsWith($" Neither {reportPath} nor {summaryPath} was written.\n");
            await Assert.That(exit).IsEqualTo(1);
            await Assert.That(pipeline.Out.ToString()).IsEmpty();
            await Assert.That(await pipeline.ReadReportBytesAsync(41)).IsEqualTo(report);
            await Assert.That(await pipeline.ReadSummaryAsync(41)).IsEqualTo(summary);
            await Assert.That(EntriesOf(pipeline)).IsEquivalentTo(new[] { "sprint-41.md", "sprint-41-summary.md" });
        }
        finally
        {
            File.SetAttributes(summaryPath, FileAttributes.Normal);
        }

        // Once it can be replaced, both are written, without the baseline columns.
        await pipeline.RunAllAsync(["report", "--sprint", "41"]);
        await Assert.That(await pipeline.ReadSummaryAsync(41)).Contains(HeadWithoutBaseline);
        await Assert.That(summary).Contains(HeadWithBaseline);
    }

    [Test]
    public async Task When_the_summary_cannot_be_put_in_place_after_the_report_the_message_says_the_report_was_written_and_the_summary_was_not()
    {
        // A folder where the summary should be: no file is in the way, so nothing refuses before the report is
        // put in place, and the summary cannot be put in place after it.
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);
        await pipeline.RunAllAsync(["backfill"], ["derive"]);
        pipeline.Out.GetStringBuilder().Clear();
        var (reportPath, summaryPath) = PathsOf(pipeline, 41);
        Directory.CreateDirectory(summaryPath);

        var exit = await pipeline.RunAsync("report", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).StartsWith($"Wrote {reportPath}, but not {summaryPath}: ")
            .And.EndsWith(" Run report again for this sprint once that file can be written.\n");
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(await pipeline.ReadReportAsync(41)).StartsWith("# Fake Sprint 41 (");
        await Assert.That(Directory.Exists(summaryPath)).IsTrue();
        await Assert.That(EntriesOf(pipeline)).IsEquivalentTo(new[] { "sprint-41.md", "sprint-41-summary.md" });
    }

    [Test]
    public async Task When_the_report_cannot_be_put_in_place_neither_file_is_written()
    {
        // A folder where the report should be: the report is put in place first, so nothing is written.
        await using var pipeline = new PipelineHarness();
        AddSprint41OfFourIssues(pipeline.Jira);
        await pipeline.RunAllAsync(["backfill"], ["derive"]);
        pipeline.Out.GetStringBuilder().Clear();
        var (reportPath, summaryPath) = PathsOf(pipeline, 41);
        Directory.CreateDirectory(reportPath);

        var exit = await pipeline.RunAsync("report", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).StartsWith("A file could not be read or written: ")
            .And.EndsWith($" Neither {reportPath} nor {summaryPath} was written.\n");
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(EntriesOf(pipeline)).IsEquivalentTo(new[] { "sprint-41.md" });
    }

    /// <summary>
    /// Sprint 41 with four delivered issues, each in Development from the first Tuesday at 09:00. In Development,
    /// Review and QE: 1, 1 and 1 days; 2, 1 and 2; 3, 2 and 1; 4, 3 and 1. So cycle times of 3 and 5 (3 points)
    /// and of 6 and 8 (5 points).
    /// </summary>
    private static void AddSprint41OfFourIssues(FakeJira jira)
    {
        jira.AddSprint41();
        Issue(jira, 41, "FAKE-1", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 7, 9), Workflow.Review)
            .Moved(Local(2026, 1, 8, 9), Workflow.QE)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);
        Issue(jira, 41, "FAKE-2", points: 3)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Review)
            .Moved(Local(2026, 1, 9, 9), Workflow.QE)
            .Moved(Local(2026, 1, 13, 9), Workflow.Done);
        Issue(jira, 41, "FAKE-3", points: 5)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Review)
            .Moved(Local(2026, 1, 13, 9), Workflow.QE)
            .Moved(Local(2026, 1, 14, 9), Workflow.Done);
        Issue(jira, 41, "FAKE-4", points: 5)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 12, 9), Workflow.Review)
            .Moved(Local(2026, 1, 15, 9), Workflow.QE)
            .Moved(Local(2026, 1, 16, 9), Workflow.Done);
    }

    /// <summary>
    /// Sprint 42 with four delivered issues, each in Development from Tuesday 20 January at 09:00. In
    /// Development, Review and QE: 2, 3.6 and 1 days; 3, 1 and 1; 3, 1 and 1; 4, 1.4 and 1.5. So cycle times of
    /// 6.6, 5, 5 and 6.9 days.
    /// </summary>
    private static void AddSprint42OfFourIssues(FakeJira jira)
    {
        jira.AddSprint42();

        // 3.6 days in Review: Thursday 09:00 to the next Tuesday 09:00, and 14 hours and 24 minutes more.
        Issue(jira, 42, "FAKE-11", points: 3)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 22, 9), Workflow.Review)
            .Moved(Local(2026, 1, 27, 23, 24), Workflow.QE)
            .Moved(Local(2026, 1, 28, 23, 24), Workflow.Done);
        Issue(jira, 42, "FAKE-12", points: 3)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 23, 9), Workflow.Review)
            .Moved(Local(2026, 1, 26, 9), Workflow.QE)
            .Moved(Local(2026, 1, 27, 9), Workflow.Done);
        Issue(jira, 42, "FAKE-13", points: 5)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 23, 9), Workflow.Review)
            .Moved(Local(2026, 1, 26, 9), Workflow.QE)
            .Moved(Local(2026, 1, 27, 9), Workflow.Done);

        // 1.4 days in Review: Monday 09:00 to Tuesday 18:36. 1.5 in QE: to Thursday 06:36.
        Issue(jira, 42, "FAKE-14", points: 5)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 26, 9), Workflow.Review)
            .Moved(Local(2026, 1, 27, 18, 36), Workflow.QE)
            .Moved(Local(2026, 1, 29, 6, 36), Workflow.Done);
    }

    /// <summary>An issue of the sprint that went into Development at <paramref name="entered"/> and was done <paramref name="seconds"/> later.</summary>
    private static void InDevelopmentFor(FakeJira jira, long sprintId, string key, DateTimeOffset entered, int seconds) =>
        Issue(jira, sprintId, key, points: 3)
            .Moved(entered, Workflow.Development)
            .Moved(entered.AddSeconds(seconds), Workflow.Done);

    /// <summary>An estimated issue of the sprint, created as the fixtures' Monday of it begins (09:00), in New.</summary>
    private static FakeIssue Issue(FakeJira jira, long sprintId, string key, double points) =>
        jira.AddIssue(key, MondayOf(sprintId)).InSprints(sprintId).Estimated(points);

    /// <summary>Where the report of a sprint and its summary are written.</summary>
    private static (string Report, string Summary) PathsOf(PipelineHarness pipeline, long sprintId) =>
        (Path.Combine(pipeline.ReportDirectory, $"sprint-{sprintId}.md"), Path.Combine(pipeline.ReportDirectory, $"sprint-{sprintId}-summary.md"));

    /// <summary>The name of everything in the report folder, files and folders, hidden ones too: a temporary file left behind is among them.</summary>
    private static string[] EntriesOf(PipelineHarness pipeline) =>
        [.. Directory.EnumerateFileSystemEntries(pipeline.ReportDirectory).Select(path => Path.GetFileName(path))];

    /// <summary>The cells of the table row whose first cell is <paramref name="first"/>, or whose first cell is it with the report's adjusted mark after it.</summary>
    private static string[] CellsOf(string markdown, string first)
    {
        var rows = markdown.Split('\n')
            .Where(line => line.StartsWith("| ", StringComparison.Ordinal))
            .Select(line => line[2..^2].Split(" | "))
            .Where(cells => cells[0] == first || cells[0] == first + ReportText.LeftOut.Mark)
            .ToList();
        return rows is [var row] ? row : throw new InvalidOperationException($"Expected one row for '{first}', found {rows.Count}.");
    }
}
