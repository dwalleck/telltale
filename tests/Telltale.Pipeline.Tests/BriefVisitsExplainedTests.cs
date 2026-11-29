using System.Text.Json.Nodes;
using Telltale.Core.Derive;
using Telltale.Pipeline.Tests.Harness;
using Telltale.Reporting;
using Telltale.Storage.Sqlite;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// What a report says about brief visits besides the counts (GLOSSARY: Brief visit; owner decisions D58 to
/// D63): a paragraph of the method note, printed only when a status is listed under
/// <c>briefVisitThresholds</c>. It also covers
/// what listing a status must not change: the console of <c>derive</c> and <c>run</c>, the footer's changelog
/// anomaly count, and the baseline columns. Sprint 41 runs from Monday 5 January 2026, 09:00, to Monday the
/// 19th, 10:00. Its team is five people, each with an issue that stays in New; four of them also have an
/// issue that passed through Development in twenty seconds, and the fifth one that stayed there two days.
/// </summary>
public class BriefVisitsExplainedTests
{
    private const string LastParagraphBefore = "- Work that has since been removed from Jira stays in the figures until the next backfill.\n";

    // The paragraph's sentences that hold no number.
    private const string WhatABriefVisitIs =
        "- A brief visit is one unbroken stay in a status that ended and was shorter than the status's threshold."
        + " It is measured in clock time over the issue's whole history: weekends and holidays count, and the stay is not clipped to the sprint."
        + ReportText.BriefVisitsParagraph.TheCountIsOfTheRow
        + ReportText.Treatment.NothingIsDone
        + " A short median in the time in status table does not show how many issues had a brief visit.";

    private const string ACountOfNothingReadsZero = ReportText.BriefVisitsParagraph.ACountOfNothingReadsZero;

    private const string AStatusWithNoRowHasNoLine = ReportText.BriefVisitsParagraph.AStatusWithNoRowHasNoLine;

    // The sentences on the footer's cycle time line, which the footer has here because Development is a work status.
    private const string TheCycleTimeLine = ReportText.Treatment.TheCycleTimeLine + ReportText.Treatment.TheyAreInTheFigures;

    private const string ANumberOfNothingReadsZero = ReportText.Treatment.ANumberOfNothingReadsZero;

    private const string WhenTheRuleWasAdded =
        " This rule was added on 2026-11-12, after the first run on real data: the thresholds were chosen with knowledge of results, and the counts describe data quality and are not a success criterion.\n";

    private const string Footer =
        """

        ---

        - As-of time: 2026-02-03 12:00 -06:00 (America/Chicago)
        - Issues with changelog anomalies, in the whole store: 0
        - Issues delivered between sprints, in the whole store: 0

        """;

    [Test]
    public async Task With_a_status_listed_the_method_note_ends_with_a_paragraph_on_brief_visits_and_the_footer_follows_it()
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        await Assert.That(await pipeline.ReadReportAsync(41)).EndsWith(
            LastParagraphBefore
            + WhatABriefVisitIs
            + ACountOfNothingReadsZero
            + AStatusWithNoRowHasNoLine
            + TheCycleTimeLine + ANumberOfNothingReadsZero + ReportText.Treatment.TheCycleTimeLineWasAdded
            + WhenTheRuleWasAdded
            + Footer.ReplaceLineEndings("\n")
            + "- Fake Development: 4 issues had a visit shorter than 5 minutes\n"
            + ReportText.CyclesThatStartWithBriefVisit("4"));
    }

    [Test]
    public async Task A_sprint_with_no_brief_visit_line_still_has_the_paragraph_when_a_status_is_listed()
    {
        // Review is listed and nobody of sprint 41 was ever in Review here, so the footer has no brief visit line.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        pipeline.Jira.AddIdleTeam(Local(2026, 1, 2, 9), 41);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Review.Id] = 5 };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        // Review is a work status, so the footer has its cycle time line, and no delivered issue to count.
        await Assert.That(report).EndsWith(WhenTheRuleWasAdded + Footer.ReplaceLineEndings("\n") + ReportText.CyclesThatStartWithBriefVisit("0"));
        await Assert.That(report).Contains("\n- A brief visit is ");
    }

    [Test]
    public async Task The_paragraph_says_that_a_count_of_nothing_reads_0_and_which_listed_status_has_no_line()
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).Contains(
            LastParagraphBefore + WhatABriefVisitIs + ACountOfNothingReadsZero + AStatusWithNoRowHasNoLine
            + TheCycleTimeLine + ANumberOfNothingReadsZero + ReportText.Treatment.TheCycleTimeLineWasAdded + WhenTheRuleWasAdded + "\n---\n");
        await Assert.That(report).Contains("\n- Fake Development: 4 issues had ");
    }

    [Test]
    public async Task What_the_paragraph_says_of_a_count_of_nothing_is_what_the_footer_line_of_one_reads()
    {
        // Nobody had a brief visit to Review: the four issues stayed there two days.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5, [Workflow.Review.Id] = 2 };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).EndsWith("- Fake Development: 4 issues had a visit shorter than 5 minutes\n- Fake Review: 0 issues had a visit shorter than 2 minutes\n" + ReportText.CyclesThatStartWithBriefVisit("4"));
        await Assert.That(report).Contains(ACountOfNothingReadsZero);
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task With_no_status_listed_the_report_says_nothing_of_brief_visits_and_the_method_note_is_what_it_was(bool emptySetting)
    {
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        if (emptySetting)
        {
            pipeline.Config["briefVisitThresholds"] = new JsonObject();
        }

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).EndsWith(LastParagraphBefore + Footer.ReplaceLineEndings("\n"));
        await Assert.That(report).Contains(ReportText.PeopleInTheReport);
        await Assert.That(report).DoesNotContain("brief visit");
        await Assert.That(report).DoesNotContain("briefVisitThresholds");
    }

    [Test]
    public async Task A_baseline_sprints_counts_are_in_its_own_report_and_the_reported_sprints_baseline_columns_gain_nothing()
    {
        // Sprint 41 is the baseline: four of its issues had a brief visit to Development. In sprint 42 three had.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        pipeline.Jira.AddSprint42();
        pipeline.Jira.AddIdleTeam(Local(2026, 1, 19, 11), 42);
        foreach (var (person, number) in People.Team.Take(3).Select((person, index) => (person, index + 21)))
        {
            Scenarios.CaughtUp(pipeline.Jira, $"FAKE-{number}", person, sprintId: 42);
        }

        pipeline.Config["baselineSprintIds"] = new JsonArray("41");
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "42"], ["report", "--sprint", "41"]);

        // The reported sprint: the tables have the baseline columns they had, and the footer has its own count
        // and no other. There is no baseline count (owner decision D63).
        var reported = await pipeline.ReadReportAsync(42);
        await Assert.That(reported).Contains(ReportText.TimeInStatusHeaderWithBaseline);
        await Assert.That(reported).Contains("\n| Fake Development | 3 | 0.0 | 0.0 | 0.0 |\n");
        await Assert.That(reported).EndsWith(
            "- Issues delivered between sprints, in the whole store: 0\n"
            + "- Fake Development: 3 issues had a visit shorter than 5 minutes\n"
            + ReportText.CyclesThatStartWithBriefVisit("3"));
        await Assert.That(reported).DoesNotContain("4 issues had");
        await Assert.That(reported.Split('\n').Count(line => line.Contains("a visit shorter than", StringComparison.Ordinal))).IsEqualTo(1);

        // The baseline sprint's count is read by reporting on that sprint.
        await Assert.That(await pipeline.ReadReportAsync(41)).EndsWith(
            "- Issues delivered between sprints, in the whole store: 0\n"
            + "- Fake Development: 4 issues had a visit shorter than 5 minutes\n"
            + ReportText.CyclesThatStartWithBriefVisit("4"));
    }

    [Test]
    public async Task The_console_of_derive_and_run_and_the_anomaly_count_are_the_same_with_and_without_brief_visits_in_the_data()
    {
        // Three stores. In the first, four issues passed through Development in twenty seconds and Development
        // is listed. In the second, the same issues stayed there two hours: no brief visit. The third is the
        // first without the setting. Each has three people's issues with a changelog anomaly.
        await using var withBriefVisits = new PipelineHarness();
        await using var withNone = new PipelineHarness();
        await using var withoutTheSetting = new PipelineHarness();
        foreach (var (pipeline, secondsInDevelopment, listed) in new[] { (withBriefVisits, 20, true), (withNone, 7200, true), (withoutTheSetting, 20, false) })
        {
            pipeline.Jira.AddSprint41();
            pipeline.Jira.AddIdleTeam(Local(2026, 1, 2, 9), 41);
            foreach (var (person, number) in People.Team.Take(4).Select((person, index) => (person, index + 1)))
            {
                Scenarios.CaughtUp(pipeline.Jira, $"FAKE-{number}", person, secondsInDevelopment: secondsInDevelopment);
            }

            foreach (var (person, number) in People.Team.Take(3).Select((person, index) => (person, index + 11)))
            {
                pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(person).InSprints(41)
                    .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                    .NowIn(Workflow.Review);
            }

            if (listed)
            {
                pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
            }

            await pipeline.RunAllAsync(["backfill"], ["derive"], ["run", "--sprint", "41"]);
        }

        // The fixture is what it claims: the first store has brief visits and the second has none.
        await Assert.That(await withBriefVisits.ReadReportAsync(41)).EndsWith("\n- Fake Development: 4 issues had a visit shorter than 5 minutes\n" + ReportText.CyclesThatStartWithBriefVisit("4"));
        await Assert.That(await withNone.ReadReportAsync(41)).EndsWith("\n- Fake Development: 0 issues had a visit shorter than 5 minutes\n" + ReportText.CyclesThatStartWithBriefVisit("0"));

        // Standard error is where derive logs the anomalies; standard output names the report's path.
        var expectedError = ConsoleOf(withoutTheSetting.Error, withoutTheSetting);
        var expectedOut = ConsoleOf(withoutTheSetting.Out, withoutTheSetting);
        await Assert.That(expectedError).Contains("Changelog anomalies: 3 across 3 issues");
        await Assert.That(expectedOut).Contains("Wrote ");
        foreach (var pipeline in new[] { withBriefVisits, withNone })
        {
            await Assert.That(ConsoleOf(pipeline.Error, pipeline)).IsEqualTo(expectedError);
            await Assert.That(ConsoleOf(pipeline.Out, pipeline)).IsEqualTo(expectedOut);
        }

        foreach (var pipeline in new[] { withBriefVisits, withNone, withoutTheSetting })
        {
            await Assert.That(await pipeline.ReadReportAsync(41)).Contains("\n- Issues with changelog anomalies, in the whole store: 3\n");
        }
    }

    [Test]
    [Arguments(0.00001, "0.00001", 0)]
    [Arguments(0.000000005, "0.000000005", 0)]
    [Arguments(0.5, "0.5", 4)]
    [Arguments(0.69, "0.69", 4)]
    [Arguments(2.5, "2.5", 4)]
    [Arguments(5, "5", 4)]
    public async Task The_footer_prints_a_threshold_in_plain_digits_never_with_an_exponent_and_the_view_holds_the_same_number(double minutes, string printed, int counted)
    {
        // The four visits lasted twenty seconds. A count of nothing is printed too.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = minutes };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        // Each of the four issues counted is delivered, and its cycle starts with that visit.
        await Assert.That(await pipeline.ReadReportAsync(41)).EndsWith(
            $"\n- Fake Development: {counted} issues had a visit shorter than {printed} minutes\n" + ReportText.CyclesThatStartWithBriefVisit($"{counted}"));
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, $"SELECT threshold_minutes = {printed} AS the_same_number FROM brief_visits_per_sprint WHERE sprint_id = '41';"))
            .IsEqualTo("| the_same_number |\n| --- |\n| 1 |\n");
    }

    [Test]
    public async Task The_report_takes_whether_a_status_is_listed_from_the_record_of_the_derived_data()
    {
        // A caller of the report hands it what the derived data was built under, and nothing about brief visits
        // besides: the paragraph is there because the record says a status was listed, as the lines are.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(pipeline.Jira);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        await pipeline.RunAllAsync(["backfill"], ["derive"]);

        var store = new SqliteStore(pipeline.DatabasePath);
        var derivedFrom = await store.ReadDerivedSourceAsync();
        var report = await SprintReport.RenderAsync(store, "41", TimeZoneInfo.FindSystemTimeZoneById(ZoneId), baselineSprintIds: [], derivedFrom!);

        await Assert.That(report).EndsWith(
            WhenTheRuleWasAdded
            + Footer.ReplaceLineEndings("\n")
            + "- Fake Development: 4 issues had a visit shorter than 5 minutes\n"
            + ReportText.CyclesThatStartWithBriefVisit("4"));
    }

    /// <summary>What a harness's console writer holds, with the harness's own temporary directory taken out so that two harnesses can be compared.</summary>
    private static string ConsoleOf(StringWriter console, PipelineHarness pipeline) =>
        console.ToString().ReplaceLineEndings("\n").Replace(pipeline.Directory, "<directory>", StringComparison.Ordinal);

    /// <summary>
    /// Sprint 41 with its team of five idle in New, four issues <see cref="Scenarios.CaughtUp"/> of four people, and a
    /// fifth person's issue that did two days in Development: a Development row of five issues, four of them
    /// with a brief visit.
    /// </summary>
    private static void AddSprint41WithFourCaughtUpIssuesInADevelopmentRowOfFive(FakeJira jira)
    {
        jira.AddSprint41();
        jira.AddIdleTeam(Local(2026, 1, 2, 9), 41);
        foreach (var (person, number) in People.Team.Take(4).Select((person, index) => (person, index + 1)))
        {
            Scenarios.CaughtUp(jira, $"FAKE-{number}", person);
        }

        jira.AddIssue("FAKE-5", Local(2026, 1, 5, 9)).AssignedTo(People.Five).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
    }
}
