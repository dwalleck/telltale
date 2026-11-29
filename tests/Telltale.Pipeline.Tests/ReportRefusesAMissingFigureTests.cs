using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// A figure a metric view does not give is never printed as a number. Every view gives every figure of every
/// row it has (a count of nothing is 0, ADR-0009), so a row without one is a fault, or a view changed by hand:
/// the report is refused and no file is written, where a missing figure read as nothing would print 0 or 0.0.
/// A baseline cell is the exception: the baseline has no row for a bucket or status none of its sprints has,
/// and the cell reads "none".
/// </summary>
public class ReportRefusesAMissingFigureTests
{
    private static readonly string DevelopmentId = Workflow.Development.Id;

    /// <summary>Each metric view the report prints a figure of, replaced by one row for sprint 41 that lacks one figure.</summary>
    public static IEnumerable<(string View, string Definition)> ViewsWithoutAFigure() =>
    [
        ("delivered_per_sprint",
            "SELECT w.sprint_id, s.name AS sprint_name, s.state, w.started, w.ended, s.planned_end, NULL AS delivered_count FROM sprint_window w JOIN sprint s ON s.sprint_id = w.sprint_id"),
        ("cycle_time_per_sprint_and_bucket",
            "SELECT '41' AS sprint_id, 3.0 AS point_bucket, NULL AS issue_count, 2.0 AS median_business_days, 2.0 AS p85_business_days, 2.0 AS median_calendar_days, 2.0 AS p85_calendar_days"),
        ("cycle_time_per_sprint_and_bucket",
            "SELECT '41' AS sprint_id, 3.0 AS point_bucket, 4 AS issue_count, 2.0 AS median_business_days, NULL AS p85_business_days, 2.0 AS median_calendar_days, 2.0 AS p85_calendar_days"),
        ("time_in_status_per_sprint",
            $"SELECT '41' AS sprint_id, '{DevelopmentId}' AS status_id, 'Fake Development' AS status_name, 4 AS board_position, 4 AS issue_count, NULL AS median_business_days, 8.0 AS total_business_days"),
        ("time_in_status_per_sprint",
            $"SELECT '41' AS sprint_id, '{DevelopmentId}' AS status_id, 'Fake Development' AS status_name, 4 AS board_position, 4 AS issue_count, 2.0 AS median_business_days, NULL AS total_business_days"),
        ("data_quality",
            "SELECT (SELECT as_of FROM run) AS as_of, (SELECT time_zone FROM run) AS time_zone, NULL AS anomaly_issue_count, 0 AS delivered_between_sprints_count"),
        ("data_quality",
            "SELECT (SELECT as_of FROM run) AS as_of, (SELECT time_zone FROM run) AS time_zone, 0 AS anomaly_issue_count, NULL AS delivered_between_sprints_count"),
        ("brief_visits_per_sprint",
            $"SELECT '41' AS sprint_id, '{DevelopmentId}' AS status_id, 'Fake Development' AS status_name, 4 AS board_position, 5.0 AS threshold_minutes, NULL AS brief_visit_issue_count, 0 AS left_out_issue_count"),
        ("brief_visits_per_sprint",
            $"SELECT '41' AS sprint_id, '{DevelopmentId}' AS status_id, 'Fake Development' AS status_name, 4 AS board_position, 5.0 AS threshold_minutes, 4 AS brief_visit_issue_count, NULL AS left_out_issue_count"),
        ("cycle_starts_with_brief_visit_per_sprint",
            "SELECT '41' AS sprint_id, NULL AS issue_count"),
    ];

    [Test]
    [MethodDataSource(nameof(ViewsWithoutAFigure))]
    public async Task A_report_is_refused_and_no_file_is_written_when_a_metric_view_has_a_row_without_a_figure(string view, string definition)
    {
        // Four people's issues caught up through Development, which is listed, and brief visits are left out
        // of both metrics: so the report reads every figure of every view, the number left out included.
        await using var pipeline = new PipelineHarness();
        Scenarios.AddSprint41WithFourAssignees(pipeline.Jira);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [DevelopmentId] = 5 };
        pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = "exclude", ["cycleTime"] = "exclude" };
        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);
        var written = await pipeline.ReadReportBytesAsync(41);
        File.Delete(Path.Combine(pipeline.ReportDirectory, "sprint-41.md"));
        await pipeline.ExecuteAsync($"DROP VIEW {view}; CREATE VIEW {view} AS {definition};");
        pipeline.Out.GetStringBuilder().Clear();

        var exit = await pipeline.RunAsync("report", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"The metric view {view} has a row without a figure the report needs, so no report was written. Run derive, which rebuilds the views. If the report is refused again, the fault is in the tool.\n");
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(File.Exists(Path.Combine(pipeline.ReportDirectory, "sprint-41.md"))).IsFalse();

        // Derive rebuilds the views, and the report is the one it was.
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);
        await Assert.That(await pipeline.ReadReportBytesAsync(41)).IsEqualTo(written);
    }
}
