using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.HarnessSteps;
using static Telltale.Pipeline.Tests.Harness.Scenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The brief visit count of a row with few people behind it (GLOSSARY: Brief visit; ADR-0009): the count is of
/// every issue with a brief visit, whoever it is assigned to, and a count of nothing reads 0, in the report
/// and through <c>query</c>. No count is withheld for the number of people behind it.
/// <para>
/// Most tests are set in one store (<see cref="AddStore"/>). Its Development row in sprint 41 is eight issues
/// that each spent the last twenty seconds of a Friday there: two each for two people, one each for three
/// more, and one nobody is assigned to. A test says which of them left Development at midnight, a visit of
/// twenty seconds, and the others stay until ten on Saturday morning. The weekend counts toward no figure, so
/// two such stores differ in who had a brief visit and in nothing else a metric view shows.
/// </para>
/// </summary>
public class BriefVisitCountOfAnyGroupTests
{
    private const string ViewHead =
        "| sprint_id | status_id | status_name | board_position | threshold_minutes | brief_visit_issue_count |\n| --- | --- | --- | --- | --- | --- |\n";

    private const string ViewSql =
        "SELECT sprint_id, status_id, status_name, board_position, threshold_minutes, brief_visit_issue_count FROM brief_visits_per_sprint ORDER BY sprint_id, board_position;";

    private const string ViewOfSprint41Sql =
        "SELECT sprint_id, status_id, status_name, board_position, threshold_minutes, brief_visit_issue_count FROM brief_visits_per_sprint WHERE sprint_id = '41' ORDER BY board_position;";

    private const string ReviewOfThree = "- Fake Review: 3 issues had a visit shorter than 2 minutes";

    /// <summary>The two listed statuses' IDs, for the rows <c>query</c> prints.</summary>
    private static readonly string DevelopmentId = Workflow.Development.Id;

    private static readonly string ReviewId = Workflow.Review.Id;

    /// <summary>The Development row of sprint 41 in <see cref="AddStore"/>, by the number a test names an issue with.</summary>
    private static readonly (int Number, FakePerson? Assignee)[] DevelopmentRow =
    [
        (1, People.One), (2, People.One), (3, People.Two), (4, People.Two), (5, People.Three), (6, People.Four), (7, People.Five), (8, null),
    ];

    [Test]
    [Arguments("", "0 issues")]
    [Arguments("1", "1 issue")]
    [Arguments("1,2,3,4", "4 issues")]
    [Arguments("8", "1 issue")]
    [Arguments("1,3,8", "3 issues")]
    [Arguments("1,3,5", "3 issues")]
    [Arguments("1,3,5,8", "4 issues")]
    public async Task The_count_is_of_every_issue_with_a_brief_visit_whoever_it_is_assigned_to_and_nobody_is_needed_behind_it(string briefVisits, string counted)
    {
        // Nobody; one person; four issues of two people; an unassigned issue alone; two people and an
        // unassigned issue; three people; three people and the unassigned issue.
        await using var pipeline = new PipelineHarness();
        AddStore(pipeline, Numbers(briefVisits));

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).Contains("\n| Fake Development | 8 | 0.0 | 0.0 |\n");

        // The footer's cycle time line: the three issues that passed through Review, and each issue of the
        // Development row that left it at midnight.
        await Assert.That(report).EndsWith($"\n- Fake Development: {counted} had a visit shorter than 5 minutes\n" + ReviewOfThree + "\n" + CycleLine(3 + Numbers(briefVisits).Length));
        await Assert.That(await QueryAsync(pipeline, ViewOfSprint41Sql)).IsEqualTo(
            ViewHead
            + $"| 41 | {Workflow.Development.Id} | Fake Development | 4 | 5 | {Numbers(briefVisits).Length} |\n"
            + $"| 41 | {Workflow.Review.Id} | Fake Review | 5 | 2 | 3 |\n");
    }

    [Test]
    public async Task A_listed_status_with_no_time_in_status_row_in_the_sprint_has_no_line_and_no_row()
    {
        // Four people's issues were caught up through Development on a Wednesday, and passed through QE in
        // twenty seconds on a Saturday: no business time there, so the sprint has no QE row (owner decision
        // D21). Nobody was in Blocked at all. All three statuses are listed.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        pipeline.Jira.AddIdleTeam(Local(2026, 1, 2, 9), 41);
        var saturday = Local(2026, 1, 10, 10);
        foreach (var (person, number) in People.Team.Take(4).Select((person, index) => (person, index + 1)))
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(person).InSprints(41)
                .Moved(Local(2026, 1, 7, 10), Workflow.Development)
                .Moved(Local(2026, 1, 7, 10).AddSeconds(20), Workflow.Review)
                .Moved(saturday, Workflow.QE)
                .Moved(saturday.AddSeconds(20), Workflow.Done);
        }

        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5, [Workflow.QE.Id] = 5, [Workflow.Blocked.Id] = 5 };

        await pipeline.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).Contains("\n| Fake Review | 4 | 2.6 | 10.3 |\n\n## Method\n");
        await Assert.That(report).EndsWith(
            """
            - Issues delivered between sprints, in the whole store: 0
            - Fake Development: 4 issues had a visit shorter than 5 minutes

            """.ReplaceLineEndings("\n") + CycleLine(4));
        await Assert.That(await QueryAsync(pipeline, ViewSql)).IsEqualTo(
            ViewHead + $"| 41 | {Workflow.Development.Id} | Fake Development | 4 | 5 | 4 |\n");
    }

    [Test]
    public async Task Sprints_of_two_people_and_of_nobody_have_their_rows_every_count_is_shown_and_a_count_of_nothing_is_0()
    {
        // Sprint 41 has two people and an issue nobody is assigned to: one person's issue and the unassigned
        // one had a brief visit to Development. Sprint 42 has one issue, unassigned, caught up through
        // Development. Nobody had a brief visit to Review.
        await using var off = new PipelineHarness();
        off.Jira.AddSprints41And42();
        FridayEvening(off.Jira, "FAKE-1", People.One, briefly: true);
        FridayEvening(off.Jira, "FAKE-2", People.Two, briefly: false);
        FridayEvening(off.Jira, "FAKE-3", assignee: null, briefly: true);
        Scenarios.CaughtUp(off.Jira, "FAKE-4", assignee: null, sprintId: 42);
        off.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5, [Workflow.Review.Id] = 2 };
        await off.RunAllAsync(["backfill"], ["derive"], ["report", "--sprint", "41"], ["report", "--sprint", "42"]);

        await Assert.That(await off.ReadReportAsync(41)).EndsWith(
            """
            - Issues delivered between sprints, in the whole store: 0
            - Fake Development: 2 issues had a visit shorter than 5 minutes
            - Fake Review: 0 issues had a visit shorter than 2 minutes

            """.ReplaceLineEndings("\n") + CycleLine(2));
        await Assert.That(await off.ReadReportAsync(42)).EndsWith(
            """
            - Issues delivered between sprints, in the whole store: 0
            - Fake Development: 1 issue had a visit shorter than 5 minutes
            - Fake Review: 0 issues had a visit shorter than 2 minutes

            """.ReplaceLineEndings("\n") + CycleLine(1));
        await Assert.That(await QueryAsync(off, ViewSql)).IsEqualTo(
            ViewHead
            + $"""
            | 41 | {DevelopmentId} | Fake Development | 4 | 5 | 2 |
            | 41 | {ReviewId} | Fake Review | 5 | 2 | 0 |
            | 42 | {DevelopmentId} | Fake Development | 4 | 5 | 1 |
            | 42 | {ReviewId} | Fake Review | 5 | 2 | 0 |

            """.ReplaceLineEndings("\n"));
    }

    [Test]
    [Arguments("SELECT sprint_id, status_id, issue_id FROM time_in_status_issue;")]
    [Arguments("SELECT issue_id, sprint_id, status_id FROM brief_visit;")]
    [Arguments("SELECT b.status_name, (SELECT COUNT(*) FROM brief_visit v WHERE v.sprint_id = b.sprint_id AND v.status_id = b.status_id) FROM brief_visits_per_sprint b;")]
    [Arguments("SELECT b.status_name, COUNT(*) FROM brief_visits_per_sprint b JOIN time_in_status_issue t ON t.sprint_id = b.sprint_id AND t.status_id = b.status_id GROUP BY b.status_name;")]
    public async Task Query_refuses_to_read_the_brief_visit_table_or_the_internal_view_of_the_issues_in_a_row_by_name(string sql)
    {
        // Both hold a row per issue, which no metric view gives (ADR-0009).
        await using var pipeline = new PipelineHarness();
        AddStore(pipeline, 1, 3);
        await pipeline.RunAllAsync(["backfill"], ["derive"]);
        pipeline.Out.GetStringBuilder().Clear();

        var exit = await pipeline.RunAsync("query", sql);

        await Assert.That(exit).IsEqualTo(1);
        var error = pipeline.Error.ToString();
        await Assert.That(error).StartsWith("This query reads only the metric views (");
        await Assert.That(error).Contains("brief_visits_per_sprint, ");
        await Assert.That(error).Contains("), and it asked for something else: ");
        await Assert.That(error.TrimEnd().Split('\n').Length).IsEqualTo(1);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
    }

    [Test]
    public async Task No_account_id_name_email_or_summary_reaches_the_database_the_report_or_the_console_with_a_brief_visit_count_shown()
    {
        // PrivacyTests' scenario and scan, with a status listed, so that the line and the view's row are
        // written: one more issue, in the sprint, caught up through Development.
        await using var pipeline = new PipelineHarness();
        PrivacyScan.AddScenario(pipeline.Jira);
        pipeline.Jira.AddIssue("FAKE-7", Local(2026, 1, 5, 9)).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 7, 10), Workflow.Development, by: People.Three)
            .Moved(Local(2026, 1, 7, 10).AddSeconds(20), Workflow.Review);
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };

        await pipeline.RunAllAsync(["run", "--sprint", "41"], ["query", ViewSql]);

        // Neither delivered issue's cycle starts with a brief visit, and a count of nothing reads 0.
        await Assert.That(await pipeline.ReadReportAsync(41)).EndsWith("\n- Fake Development: 1 issue had a visit shorter than 5 minutes\n" + CycleLine(0));
        await Assert.That(pipeline.Out.ToString().ReplaceLineEndings("\n")).Contains(
            ViewHead + $"| 41 | {Workflow.Development.Id} | Fake Development | 4 | 5 | 1 |\n");
        await PrivacyScan.AssertNothingForbiddenWasWrittenAsync(pipeline);
    }

    /// <summary>The footer's cycle time line, which follows the brief visit lines, with a number shown.</summary>
    private static string CycleLine(int issues) => ReportText.CyclesThatStartWithBriefVisit(issues.ToString(System.Globalization.CultureInfo.InvariantCulture));

    /// <summary>The issue numbers a test's argument lists, as in <c>"1,3,8"</c>; none for an empty string.</summary>
    private static int[] Numbers(string list) => [.. list.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)];

    /// <summary>
    /// The store most tests are set in, with Development listed at five minutes and Review at two. Sprints 41
    /// and 42 have a team of five, whose own issues stay in New.
    /// <list type="bullet">
    /// <item>Sprint 41, Development: the eight issues of <see cref="DevelopmentRow"/>, each
    /// <see cref="FridayEvening"/>. Those numbered in <paramref name="briefVisits"/> had a brief visit.</item>
    /// <item>Sprint 41, Review: those eight, which stayed there over the weekend and on, and three more
    /// people's issues that went from New through Review in twenty seconds. So three people are behind a count
    /// of three.</item>
    /// <item>Sprint 42: three people's issues, each <see cref="Scenarios.CaughtUp"/> in sprint 42. So three people are behind
    /// a Development count of three, and nobody had a brief visit to Review.</item>
    /// </list>
    /// </summary>
    private static void AddStore(PipelineHarness pipeline, params int[] briefVisits)
    {
        var jira = pipeline.Jira;
        jira.AddSprints41And42();
        jira.AddIdleTeam(Local(2026, 1, 2, 9), 41, 42);
        foreach (var (number, assignee) in DevelopmentRow)
        {
            FridayEvening(jira, $"FAKE-{number}", assignee, briefly: briefVisits.Contains(number));
        }

        foreach (var (person, number) in People.Team.Skip(2).Select((person, index) => (person, index + 21)))
        {
            jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(person).InSprints(41)
                .Moved(Local(2026, 1, 7, 10), Workflow.Review)
                .Moved(Local(2026, 1, 7, 10).AddSeconds(20), Workflow.Done);
            Scenarios.CaughtUp(jira, $"FAKE-{number + 10}", person, sprintId: 42);
        }

        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5, [Workflow.Review.Id] = 2 };
    }

    /// <summary>
    /// An issue of sprint 41 that entered Development twenty seconds before midnight on Friday 9 January and
    /// left it for Review at midnight (<paramref name="briefly"/>: a visit of twenty seconds) or at ten on
    /// Saturday morning (a visit of ten hours), and was done on Tuesday the 13th at 10:00. Either way it spent
    /// twenty seconds of business time in Development and the same business time in Review, so nothing but the
    /// length of its visit differs. A null <paramref name="assignee"/> leaves it unassigned.
    /// </summary>
    private static FakeIssue FridayEvening(FakeJira jira, string key, FakePerson? assignee, bool briefly)
    {
        var midnight = Local(2026, 1, 10);
        var issue = jira.AddIssue(key, Local(2026, 1, 5, 9)).InSprints(41)
            .Moved(midnight.AddSeconds(-20), Workflow.Development)
            .Moved(briefly ? midnight : midnight.AddHours(10), Workflow.Review)
            .Moved(Local(2026, 1, 13, 10), Workflow.Done);
        return assignee is null ? issue : issue.AssignedTo(assignee);
    }
}
