using System.Globalization;
using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.HarnessSteps;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The number of issues left out of a status's row when brief visits are left out of time in status
/// (GLOSSARY: Treatment; owner decisions D84, D93 and D98), in the report and through <c>query</c>. It is
/// shown whoever is behind the issues, and a number of nothing reads 0 (ADR-0009).
/// Sprint 41 runs from Monday 5 January 2026, 09:00, to Monday the 19th, 10:00, and sprint 42 for the two
/// weeks after it. Unless a test says otherwise each has a team of five people, each with an issue that stays
/// in New; the tests add the issues that pass through the work statuses. Development is listed with a
/// threshold of five minutes, and where a test lists Review, with two.
/// </summary>
public class IssuesLeftOutOfARowTests
{
    /// <summary>The brief visit rows with the left-out number, as <c>query</c> prints them.</summary>
    private const string LeftOutSql =
        "SELECT sprint_id, status_name, brief_visit_issue_count, left_out_issue_count FROM brief_visits_per_sprint ORDER BY sprint_id, board_position;";

    private const string LeftOutHead =
        "| sprint_id | status_name | brief_visit_issue_count | left_out_issue_count |\n| --- | --- | --- | --- |\n";

    /// <summary>The Development row of each sprint's time in status table. Days are rounded to a thousandth.</summary>
    private const string DevelopmentRowSql =
        "SELECT sprint_id, status_name, issue_count, ROUND(median_business_days, 3) AS median_business_days, ROUND(total_business_days, 3) AS total_business_days FROM time_in_status_per_sprint WHERE status_name = 'Fake Development' ORDER BY sprint_id;";

    private const string DevelopmentRowHead =
        "| sprint_id | status_name | issue_count | median_business_days | total_business_days |\n| --- | --- | --- | --- | --- |\n";

    private const string BucketsSql =
        "SELECT sprint_id, point_bucket, issue_count, median_business_days, p85_business_days, median_calendar_days, p85_calendar_days FROM cycle_time_per_sprint_and_bucket ORDER BY sprint_id, point_bucket;";

    private const string BucketsHead =
        "| sprint_id | point_bucket | issue_count | median_business_days | p85_business_days | median_calendar_days | p85_calendar_days |\n| --- | --- | --- | --- | --- | --- | --- |\n";

    private const string CycleStartsSql = "SELECT sprint_id, issue_count FROM cycle_starts_with_brief_visit_per_sprint ORDER BY sprint_id;";

    private const string CycleStartsHead = "| sprint_id | issue_count |\n| --- | --- |\n";

    private const string Mark = ReportText.LeftOut.Mark;

    [Test]
    public async Task The_view_and_the_footer_give_the_number_of_issues_left_out_of_a_row_and_under_count_the_view_gives_none()
    {
        // Four people's issues went through Development in twenty seconds, and one of them came back for two
        // days. Three more people's issues did two days there.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithItsTeam(pipeline.Jira);
        foreach (var (person, number) in People.Team.Take(4).Select((person, index) => (person, index + 1)))
        {
            var issue = pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(person).InSprints(41)
                .Moved(Local(2026, 1, 7, 10), Workflow.Development)
                .Moved(Local(2026, 1, 7, 10).AddSeconds(20), Workflow.Review);
            if (number == 4)
            {
                issue.Moved(Local(2026, 1, 8, 9), Workflow.Development).Moved(Local(2026, 1, 12, 9), Workflow.Review);
            }
        }

        AddTwoDaysInDevelopmentForThreePeople(pipeline.Jira);
        ListDevelopment(pipeline);

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);
        var counted = await QueryAsync(pipeline, LeftOutSql);
        var countedReport = await pipeline.ReadReportAsync(41);
        LeaveBriefVisitsOut(pipeline, ofCycleTime: false);
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // Counted: nothing is left out, so there is no number. The line is what it was.
        await Assert.That(counted).IsEqualTo(LeftOutHead + "| 41 | Fake Development | 4 | NULL |\n");
        await Assert.That(countedReport).Contains("\n- Fake Development: 4 issues had a visit shorter than 5 minutes\n");

        // Left out: four issues had a brief visit, and three of them had no other business time in Development. The
        // row is the four that remain.
        await Assert.That(await QueryAsync(pipeline, LeftOutSql)).IsEqualTo(LeftOutHead + "| 41 | Fake Development | 4 | 3 |\n");
        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).Contains("\n| Fake Development" + Mark + " | 4 | 2.0 | 8.0 |\n");
        await Assert.That(report).Contains("\n- Fake Development: 4 issues had a visit shorter than 5 minutes" + ReportText.LeftOutOfTheRow("3") + "\n");

        // The count less the number left out is the number of issues that had a brief visit and are still in
        // the row. Here it is one person's issue.
        await Assert.That(await QueryAsync(
            pipeline,
            "SELECT brief_visit_issue_count - left_out_issue_count AS had_a_brief_visit_and_are_still_in_the_row FROM brief_visits_per_sprint;")).IsEqualTo(
            "| had_a_brief_visit_and_are_still_in_the_row |\n| --- |\n| 1 |\n");
    }

    [Test]
    [Arguments(4)]
    [Arguments(2)]
    public async Task A_status_whose_every_issue_was_left_out_has_no_row_and_a_footer_line_that_still_explains_it(int people)
    {
        // The only issues in Development were caught up through it in twenty seconds: four people's, or two
        // people's.
        await using var pipeline = new PipelineHarness();
        AddSprint41WithItsTeam(pipeline.Jira);
        foreach (var (person, number) in People.Team.Take(people).Select((person, index) => (person, index + 1)))
        {
            Scenarios.CaughtUp(pipeline.Jira, $"FAKE-{number}", person);
        }

        ListDevelopment(pipeline);
        LeaveBriefVisitsOut(pipeline, ofCycleTime: false);

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        // The line is there with no row above it (D98).
        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).DoesNotContain("| Fake Development");
        await Assert.That(report).Contains($"\n- Fake Development: {people} issues had a visit shorter than 5 minutes" + ReportText.LeftOutOfTheRow($"{people}") + "\n");
        await Assert.That(await QueryAsync(pipeline, DevelopmentRowSql)).IsEqualTo(DevelopmentRowHead);
        await Assert.That(await QueryAsync(pipeline, LeftOutSql)).IsEqualTo(LeftOutHead + $"| 41 | Fake Development | {people} | {people} |\n");
    }

    [Test]
    public async Task In_a_sprint_of_two_people_every_count_is_shown_under_exclude_and_a_count_of_nothing_is_0()
    {
        // One person's issue was caught up through Development and spent two days in Review; another's did two
        // days in Development. Nobody had a brief visit to Review.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        Scenarios.CaughtUp(pipeline.Jira, "FAKE-1", People.One);
        AddTwoDaysInDevelopment(pipeline.Jira, "FAKE-2", People.Two);
        ListDevelopmentAndReview(pipeline);
        LeaveBriefVisitsOut(pipeline, ofCycleTime: true);

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).Contains("\nDelivered issues: 2\n");
        await Assert.That(report).Contains("\n| Fake Development" + Mark + " | 1 | 2.0 | 2.0 |\n| Fake Review" + Mark + " | 1 | 2.0 | 2.0 |\n");
        await Assert.That(report).EndsWith(
            "\n- Issues delivered between sprints, in the whole store: 0\n"
            + "- Fake Development: 1 issue had a visit shorter than 5 minutes" + ReportText.LeftOutOfTheRow("1") + "\n"
            + "- Fake Review: 0 issues had a visit shorter than 2 minutes" + ReportText.LeftOutOfTheRow("0") + "\n"
            + ReportText.CyclesThatStartWithBriefVisitAndHaveNoCycleTime("1"));
        await Assert.That(await QueryAsync(pipeline, LeftOutSql, CycleStartsSql)).IsEqualTo(
            LeftOutHead
            + "| 41 | Fake Development | 1 | 1 |\n"
            + "| 41 | Fake Review | 0 | 0 |\n"
            + CycleStartsHead + "| 41 | 1 |\n");
    }

    [Test]
    public async Task No_account_id_name_email_or_summary_reaches_the_database_the_report_or_the_console_with_a_number_left_out_shown()
    {
        // PrivacyTests' scenario and scan, with a status listed and brief visits left out, so
        // that the line and the view's row are written with their numbers: one more issue, in the sprint,
        // caught up through Development.
        await using var pipeline = new PipelineHarness();
        PrivacyScan.AddScenario(pipeline.Jira);
        pipeline.Jira.AddIssue("FAKE-7", Local(2026, 1, 5, 9)).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 7, 10), Workflow.Development, by: People.Three)
            .Moved(Local(2026, 1, 7, 10).AddSeconds(20), Workflow.Review);
        ListDevelopment(pipeline);
        LeaveBriefVisitsOut(pipeline, ofCycleTime: true);

        await pipeline.RunAllAsync(["run", "--sprint", "41"], ["query", LeftOutSql]);

        await Assert.That(await pipeline.ReadReportAsync(41)).EndsWith(
            "\n- Fake Development: 1 issue had a visit shorter than 5 minutes" + ReportText.LeftOutOfTheRow("1") + "\n"
            + ReportText.CyclesThatStartWithBriefVisitAndHaveNoCycleTime("0"));
        await Assert.That(pipeline.Out.ToString().ReplaceLineEndings("\n")).Contains(LeftOutHead + "| 41 | Fake Development | 1 | 1 |\n");
        await PrivacyScan.AssertNothingForbiddenWasWrittenAsync(pipeline);
    }

    /// <summary>The issue numbers a test's argument lists, as in <c>"1,3,8"</c>; none for an empty string.</summary>
    private static int[] Numbers(string list) => [.. list.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];

    /// <summary>The eight issues of <see cref="AddStore"/> that had a brief visit to Development, by the number a test names one with.</summary>
    private static readonly (int Number, FakePerson? Assignee)[] BriefVisitors =
    [
        (1, People.One), (2, People.One), (3, People.Two), (4, People.Two), (5, People.Three), (6, People.Four), (7, People.Five), (8, null),
    ];

    /// <summary>
    /// The store the tests of the number left out are set in, with Development listed at five minutes and
    /// Review at two, and brief visits left out of time in status and of cycle time. Sprints 41 and 42 have a
    /// team of five, whose own issues stay in New.
    /// <list type="bullet">
    /// <item>Sprint 41, Development: the eight issues of <see cref="BriefVisitors"/> each spent twenty seconds
    /// there on Wednesday the 7th and went back to New. Each has a second issue of the same assignee, numbered
    /// fifty higher, that spent the same twenty seconds in QE, which is not listed. One of each pair then did
    /// two days in Development, from Thursday 09:00 to Monday 09:00, and went back to New: the second issue
    /// for the pairs numbered in <paramref name="leftOut"/>, whose first issue is so left out of the row, and
    /// the first issue for the others. So the brief visit count is eight, the row that remains is eight issues
    /// of two days with the same people behind them, and the time in New and in QE is the same, whoever was
    /// left out. None of them is delivered.</item>
    /// <item>Sprint 41, Review: three more people's issues went from New through Review in twenty seconds and
    /// were done. So three people are behind a count of three, all left out, and Review has no row.</item>
    /// <item>Sprint 42: three people's issues, each <see cref="Scenarios.CaughtUp"/> in sprint 42. So three
    /// people are behind a Development count of three, all left out, and nobody had a brief visit to Review.</item>
    /// </list>
    /// </summary>
    private static void AddStore(PipelineHarness pipeline, params int[] leftOut)
    {
        var jira = pipeline.Jira;
        jira.AddSprints41And42();
        jira.AddIdleTeam(Local(2026, 1, 2, 9), 41, 42);
        var wednesday = Local(2026, 1, 7, 10);
        foreach (var (number, assignee) in BriefVisitors)
        {
            var first = jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).InSprints(41)
                .Moved(wednesday, Workflow.Development)
                .Moved(wednesday.AddSeconds(20), Workflow.New);
            var second = jira.AddIssue($"FAKE-{number + 50}", Local(2026, 1, 5, 9)).InSprints(41)
                .Moved(wednesday, Workflow.QE)
                .Moved(wednesday.AddSeconds(20), Workflow.New);
            (leftOut.Contains(number) ? second : first)
                .Moved(Local(2026, 1, 8, 9), Workflow.Development)
                .Moved(Local(2026, 1, 12, 9), Workflow.New);
            if (assignee is not null)
            {
                first.AssignedTo(assignee);
                second.AssignedTo(assignee);
            }
        }

        AddThreeIssuesThatPassedThroughReview(jira);
        foreach (var (person, number) in People.Team.Skip(2).Select((person, index) => (person, index + 31)))
        {
            Scenarios.CaughtUp(jira, $"FAKE-{number}", person, sprintId: 42);
        }

        ListDevelopmentAndReview(pipeline);
        LeaveBriefVisitsOut(pipeline, ofCycleTime: true);
    }

    /// <summary>Three issues of the team's last three people that went from New through Review in twenty seconds on Wednesday 7 January and were done: FAKE-21 to FAKE-23.</summary>
    private static void AddThreeIssuesThatPassedThroughReview(FakeJira jira)
    {
        foreach (var (person, number) in People.Team.Skip(2).Select((person, index) => (person, index + 21)))
        {
            jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(person).InSprints(41)
                .Moved(Local(2026, 1, 7, 10), Workflow.Review)
                .Moved(Local(2026, 1, 7, 10).AddSeconds(20), Workflow.Done);
        }
    }

    /// <summary>
    /// Three 3-point issues of three people, delivered in sprint 41: the first was caught up through
    /// Development in twenty seconds (<see cref="Scenarios.CaughtUp"/>), with a cycle of two days, and the
    /// other two did two days in Development. So the Development row and the 3-point bucket have three people
    /// behind them, and two once the first issue is left out.
    /// </summary>
    private static void AddThreePeoplesIssuesOfWhichOneWasCaughtUp(FakeJira jira)
    {
        Scenarios.CaughtUp(jira, "FAKE-1", People.One).Estimated(3);
        Scenarios.Delivered(jira, 41, "FAKE-2", points: 3, People.Two, days: 2);
        Scenarios.Delivered(jira, 41, "FAKE-3", points: 3, People.Three, days: 2);
    }

    private static void ListDevelopment(PipelineHarness pipeline) =>
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };

    private static void ListDevelopmentAndReview(PipelineHarness pipeline) =>
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5, [Workflow.Review.Id] = 2 };

    /// <summary>Leaves brief visits out of time in status and, with <paramref name="ofCycleTime"/>, of cycle time too.</summary>
    private static void LeaveBriefVisitsOut(PipelineHarness pipeline, bool ofCycleTime) =>
        pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = "exclude", ["cycleTime"] = ofCycleTime ? "exclude" : "count" };

    /// <summary>Sprint 41 as the harness has it, and a team of five whose issues stay in New through it.</summary>
    private static void AddSprint41WithItsTeam(FakeJira jira)
    {
        jira.AddSprint41();
        jira.AddIdleTeam(Local(2026, 1, 2, 9), 41);
    }

    /// <summary>Three issues with two days in Development (<see cref="AddTwoDaysInDevelopment"/>), of the team's last three people: FAKE-11 to FAKE-13.</summary>
    private static void AddTwoDaysInDevelopmentForThreePeople(FakeJira jira)
    {
        foreach (var (person, number) in People.Team.Skip(2).Select((person, index) => (person, index + 11)))
        {
            AddTwoDaysInDevelopment(jira, $"FAKE-{number}", person);
        }
    }

    /// <summary>An issue of sprint 41 that was in Development from Tuesday 6 January 09:00 to Thursday 09:00, and then done.</summary>
    private static FakeIssue AddTwoDaysInDevelopment(FakeJira jira, string key, FakePerson assignee) =>
        jira.AddIssue(key, Local(2026, 1, 5, 9)).AssignedTo(assignee).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
}
