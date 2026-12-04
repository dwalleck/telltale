using System.Globalization;
using System.Text;
using Telltale.Core;
using Telltale.Core.Storage;

namespace Telltale.Reporting;

/// <summary>
/// The one-table summary of a sprint, written beside its report (owner decisions D164 to D167): the sprint's
/// name, then one row for each status with the work role, in board order, and one for cycle time over all point
/// buckets, with the median and the P85 in business days and, with baseline sprints, each figure's difference
/// from the baseline's. Nothing else: no note, no method, no footer. It reads metric views only, the ones the
/// report reads for the same figures, so it takes them under the treatment of brief visits the derived data was
/// built with, as the report does. Only <see cref="SprintReport.WriteAsync"/> renders it, after the report.
/// </summary>
internal static class SprintSummary
{
    /// <summary>What a cell says for a figure with no data: a work status no issue was in, a sprint with no cycle time, or a difference that cannot be taken.</summary>
    private const string NoData = "none";

    /// <summary>The summary's file name for a sprint, beside <see cref="SprintReport.FileName"/>.</summary>
    public static string FileName(string sprintId) => $"sprint-{sprintId}-summary.md";

    /// <summary>
    /// Renders the summary of a sprint the report has found in the store: the report, rendered first, refuses
    /// one it has not, so the sprint's row is there.
    /// With <paramref name="withBaseline"/> (baseline sprints are configured) each figure is followed by its
    /// difference from the baseline's. A row of a view without a figure the summary needs stops it, as a figure
    /// missing from the report stops the report.
    /// </summary>
    public static async Task<string> RenderAsync(ITelltaleStore store, string sprintId, bool withBaseline, CancellationToken cancellationToken = default)
    {
        var name = (await store.QueryViewsAsync<string>(
            "SELECT sprint_name FROM delivered_per_sprint WHERE sprint_id = @sprintId;",
            new { sprintId },
            cancellationToken)).Single();

        // Every work status has a row. One no issue was in during the sprint has none in the time in status
        // view, and the baseline view has none for one no issue was in during the baseline sprints.
        var statuses = (await store.QueryViewsAsync<ViewRow>(
            """
            SELECT w.status_name AS name, t.status_id IS NOT NULL AS in_view, t.median_business_days, t.p85_business_days,
                   b.median_business_days AS baseline_median_business_days, b.p85_business_days AS baseline_p85_business_days
            FROM board_work_status w
            LEFT JOIN time_in_status_per_sprint t ON t.sprint_id = @sprintId AND t.status_id = w.status_id
            LEFT JOIN baseline_time_in_status b ON b.status_id = w.status_id
            ORDER BY w.board_position;
            """,
            new { sprintId },
            cancellationToken)).Select(row => row.Checked("time_in_status_per_sprint"));

        // A sprint with no cycle time has no row in the view, and the baseline view has one row or none.
        var cycleTime = (await store.QueryViewsAsync<ViewRow>(
            """
            SELECT 'Cycle time' AS name, 1 AS in_view, c.median_business_days, c.p85_business_days,
                   b.median_business_days AS baseline_median_business_days, b.p85_business_days AS baseline_p85_business_days
            FROM cycle_time_all_buckets_per_sprint c
            LEFT JOIN baseline_cycle_time_all_buckets b ON 1 = 1
            WHERE c.sprint_id = @sprintId;
            """,
            new { sprintId },
            cancellationToken)).SingleOrDefault() ?? new ViewRow { Name = "Cycle time" };

        var summary = new StringBuilder();
        summary.Append("# ").Append(Markdown.Text(name)).Append("\n\n");
        string[] head = withBaseline
            ? ["Status", "Median business days", "Median vs baseline", "P85 business days", "P85 vs baseline"]
            : ["Status", "Median business days", "P85 business days"];
        Markdown.AppendRow(summary, head);
        Markdown.AppendRow(summary, head.Select(_ => "---"));
        foreach (var row in statuses.Append(cycleTime.Checked("cycle_time_all_buckets_per_sprint")))
        {
            string[] cells = withBaseline
                ? [row.Name, Days(row.Median), Difference(row.Median, row.BaselineMedian), Days(row.P85), Difference(row.P85, row.BaselineP85)]
                : [row.Name, Days(row.Median), Days(row.P85)];
            Markdown.AppendRow(summary, cells.Select(Markdown.Text));
        }

        return summary.ToString();
    }

    /// <summary>A figure in days as the report writes one (<see cref="SprintReport.Days(double)"/>), or <see cref="NoData"/>.</summary>
    private static string Days(double? days) => days is { } figure ? SprintReport.Days(figure) : NoData;

    /// <summary>
    /// A figure's difference from the baseline's, (figure - baseline) / baseline, as a signed whole percent,
    /// <c>+</c> meaning more days than the baseline; or <see cref="NoData"/> when either has no data or the
    /// baseline is zero, of which no percent can be taken. It is taken of the figures as the views give them,
    /// not as the table shows them. Each is first written with 15 significant digits and taken as a decimal, as
    /// the report does with an offset in hours (owner decision D129): a double holds a figure such as 4.1 days
    /// only nearly, so a difference of exactly 2.5% would round to 2 or 3 by which side the nearest binary value
    /// fell on. A half rounds away from zero, and a difference that rounds to zero reads <c>0%</c>, never
    /// <c>-0%</c> or <c>+0%</c>.
    /// </summary>
    private static string Difference(double? figure, double? baseline)
    {
        if (figure is not { } sprint || baseline is not { } pooled || pooled == 0)
        {
            return NoData;
        }

        var percent = Math.Round((Exact(sprint) - Exact(pooled)) * 100 / Exact(pooled), MidpointRounding.AwayFromZero);
        return percent == 0 ? "0%"
            : (percent > 0 ? "+" : "") + percent.ToString(CultureInfo.InvariantCulture) + "%";
    }

    /// <summary>A figure in days as the decimal its 15 significant digits write, which drops what the binary form added.</summary>
    private static decimal Exact(double days) =>
        decimal.Parse(days.ToString("G15", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>One row of the summary: the figures of the sprint, null where it has no data, and the baseline's, null where the baseline has none.</summary>
    private sealed record Row(string Name, double? Median, double? P85, double? BaselineMedian, double? BaselineP85);

    /// <summary>A row as the query gives it. <see cref="InView"/> says whether the sprint's view has a row for it.</summary>
    private sealed class ViewRow
    {
        public string Name { get; init; } = "";

        public long InView { get; init; }

        public double? MedianBusinessDays { get; init; }

        public double? P85BusinessDays { get; init; }

        public double? BaselineMedianBusinessDays { get; init; }

        public double? BaselineP85BusinessDays { get; init; }

        /// <summary>
        /// The summary's row. A row the sprint's view has must give both figures (<see cref="Given"/>), so that
        /// one missing is never shown as no data. A baseline figure the view does not give is no data, as a
        /// baseline cell of the report is.
        /// </summary>
        public Row Checked(string view) => InView != 0
            ? new(Name, Given(MedianBusinessDays, view), Given(P85BusinessDays, view), BaselineMedianBusinessDays, BaselineP85BusinessDays)
            : new(Name, null, null, BaselineMedianBusinessDays, BaselineP85BusinessDays);
    }

    /// <summary>
    /// A figure of the sprint that the metric view <paramref name="view"/> gives in every row it has, as the
    /// report's figures are (<c>SprintReport.Given</c>). A row without one is a fault in a view, or a view
    /// changed by hand, and stops the summary. The report has been rendered by then, and its own refusals come
    /// first, so a figure this refuses is one only the summary reads: a P85 of time in status, or cycle time
    /// over all buckets. Neither file has been written (<see cref="SprintReport.WriteAsync"/>).
    /// </summary>
    private static double Given(double? figure, string view) =>
        figure ?? throw new UserFacingException(
            $"The metric view {view} has a row without a figure the sprint's summary needs, so neither the report nor its summary was written. Run derive, which rebuilds the views. If they are refused again, the fault is in the tool.");
}
