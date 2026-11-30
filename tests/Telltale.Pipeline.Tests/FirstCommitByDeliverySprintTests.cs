using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The first-commit evidence by delivery sprint (first-commit start, ticket 07; owner decisions D117, D124,
/// D125 and D129). Which issues are counted: every delivered issue whose type is not left out, under its
/// delivery sprint or, delivered between sprints, in rows of their own, with or without a pull request. And
/// the offsets, for the issues whose cycle starts with a brief visit: how many have one, on which side of the
/// first entry into a work status the first commit time lies, and the median. The figures are read as the
/// owner reads them: in the sprint report and through the <c>query</c> command.
/// </summary>
public class FirstCommitByDeliverySprintTests
{
    /// <summary>The offset figures of sprint 41, as <c>query</c> prints them.</summary>
    private const string OffsetsOfSprint41 =
        "SELECT population, issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position;";

    /// <summary>
    /// Beside the defining case, whose first commit is 72 hours before its first entry into a work status,
    /// three more issues delivered in sprint 41 whose cycle starts with a brief visit, each with one pull
    /// request of one commit: FAKE-2's was written at the very moment of its entry, FAKE-3's three hours after
    /// its entry and FAKE-4's five hours after.
    /// </summary>
    private static FakeGitHub AddOffsetsOnEitherSide(PipelineHarness pipeline)
    {
        var github = AddDefiningCase(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));
        AddPullRequestWithOneCommit(github, 7311, "FAKE-2", opened: Local(2026, 1, 7, 13), authored: Local(2026, 1, 7, 12));
        AddIssueWithABriefStart(pipeline, "FAKE-3", firstWorkEntry: Local(2026, 1, 8, 9), delivered: Local(2026, 1, 9, 16));
        AddPullRequestWithOneCommit(github, 7312, "FAKE-3", opened: Local(2026, 1, 8, 12, 30), authored: Local(2026, 1, 8, 12));
        AddIssueWithABriefStart(pipeline, "FAKE-4", firstWorkEntry: Local(2026, 1, 12, 9), delivered: Local(2026, 1, 13, 9));
        AddPullRequestWithOneCommit(github, 7313, "FAKE-4", opened: Local(2026, 1, 12, 15), authored: Local(2026, 1, 12, 14));
        return github;
    }

    [Test]
    [Arguments(41, "| All issues | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n", "1 has one, and the median offset is -72.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0.")]
    [Arguments(42, "| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n", "none has one, so there is no median.")]
    public async Task An_issue_delivered_between_sprints_is_in_no_sprints_rows_and_in_a_table_of_its_own_in_every_sprints_report(int sprint, string rowsOfTheSprint, string offsetOfTheSprint)
    {
        // Beside the defining case, delivered in sprint 41: FAKE-2, delivered in the half hour between the
        // two sprints. Its one commit was written on Thursday the 15th at noon, 24 hours before its first
        // entry into a work status, and after the issue was created.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        AddPullRequestWithOneCommit(github, 7311, "FAKE-2", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"], ["report", "--sprint", "42"]);

        // The view has the issue under no sprint, in both populations, with its pair.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT sprint_id, population, issue_count, attributed_issue_count, first_commit_issue_count, commit_predates_creation_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint ORDER BY sprint_id IS NULL, sprint_id, population_position;")).IsEqualTo(
            """
            | sprint_id | population | issue_count | attributed_issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | 1 | 1 | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | 1 | 1 | 1 | 1 | 1 | -72 | 1 | 0 | 0 |
            | 42 | delivered | 0 | 0 | 0 | 0 | NULL | NULL | NULL | NULL | NULL |
            | 42 | brief start | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |
            | NULL | delivered | 1 | 1 | 1 | 0 | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | 1 | 1 | 1 | 0 | 1 | -24 | 1 | 0 | 0 |

            """.ReplaceLineEndings("\n"));

        // Each sprint's report has its own rows first, and then the same second table and the same second offset line.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(sprint))).StartsWith(
            "## First commit evidence\n\n"
            + "| Delivered in this sprint | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |\n"
            + "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n"
            + rowsOfTheSprint
            + "\n"
            + BetweenSprintsTableHead
            + "| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsExplained
            + "- Offset for the issues whose cycle starts with a brief visit: " + offsetOfTheSprint + " " + OffsetExplained
            + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0.\n"
            + "- An issue's pull requests are");
    }

    [Test]
    public async Task Under_a_start_date_the_between_sprints_table_is_read_in_part_also_when_the_sprint_began_after_it_and_the_report_says_so_of_that_table_alone()
    {
        // Owner decision D124. Pull requests are collected from Thursday 1 January, before sprint 41 began:
        // every pull request here is collected, and the sprint's rows rest on a full read. An issue delivered
        // between sprints has no sprint that began after that date, so its rows are read in part.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        pipeline.Config["github"]!["collectFrom"] = "2026-01-01";
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        AddPullRequestWithOneCommit(github, 7311, "FAKE-2", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Under partial a count of nothing is not known: here the commits before the issue was created, and
        // the commits at and after the first entry.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT sprint_id, population, coverage, issue_count, first_commit_issue_count, commit_predates_creation_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint WHERE sprint_id IS NOT '42' ORDER BY sprint_id IS NULL, population_position;")).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | complete | 1 | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | complete | 1 | 1 | 1 | 1 | -72 | 1 | 0 | 0 |
            | NULL | delivered | partial | 1 | 1 | NULL | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | partial | 1 | 1 | NULL | 1 | -24 | 1 | NULL | NULL |

            """.ReplaceLineEndings("\n"));

        // The line on the second table follows the offset lines directly: the sprint's own rows are complete,
        // and no line says otherwise of them.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            BetweenSprintsTableHead
            + "| All issues | 1 | 1 | 1 | 1 | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | not known | not known | not known |\n"
            + "\n"
            + BetweenSprintsExplained
            + "- Offset for the issues whose cycle starts with a brief visit: 1 has one, and the median offset is -72.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0. " + OffsetExplained
            + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours. First commit time before the first entry into a work status: 1; at the same moment: not known; after it: not known.\n"
            + BetweenSprintsSourcesNotAllRead
            + "- An issue's pull requests are");

        // The table of what was read says which source and why, for that table's column alone: the sprint
        // began after the date, so the host is read for the sprint's own rows.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| GitHub | read | read from a start date |\n").And.EndsWith(
            "- GitHub is read from a start date: its pull requests are collected from a start date (collectFrom), and one last updated before it is not collected. "
            + "That counts against a sprint that began before the date, and against the issues delivered between sprints in every sprint's report: no sprint that began after the date says of them that their pull requests are all in the store.\n");
    }

    [Test]
    public async Task When_the_sprints_rows_are_read_in_part_too_the_report_says_so_of_each_table_and_names_the_source_once()
    {
        // Owner decision D124. Pull requests are collected from Saturday 10 January, after sprint 41 began.
        // Of the defining case's two, the abandoned first attempt was last updated on Wednesday the 7th and is
        // not collected; the merged one got a review on Monday the 12th and is, with its commit of Wednesday
        // 10:00, 26 hours before the first entry. FAKE-2 is delivered between the sprints, and its pull
        // request, opened on the 16th, is collected.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 12, 12));
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        AddPullRequestWithOneCommit(github, 7311, "FAKE-2", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both the sprint's rows and the rows with no sprint are partial, each with an issue and its pair.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT sprint_id, population, coverage, issue_count, first_commit_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint WHERE sprint_id IS NOT '42' ORDER BY sprint_id IS NULL, population_position;")).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | first_commit_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | partial | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | partial | 1 | 1 | 1 | -26 | 1 | NULL | NULL |
            | NULL | delivered | partial | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | partial | 1 | 1 | 1 | -24 | 1 | NULL | NULL |

            """.ReplaceLineEndings("\n"));

        // The line on the sprint's rows comes first and the line on the second table follows it. Neither
        // gives a reason: the table of what was read does, with a column for each.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(
            "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours. First commit time before the first entry into a work status: 1; at the same moment: not known; after it: not known.\n"
            + "- The sources of this evidence were not all read for this sprint: the table under \"What was read\" says which, and why. ");
        await Assert.That(section).Contains(
            "which need not be the first it had.\n" + BetweenSprintsSourcesNotAllRead
            + "- An issue's pull requests are");
        await Assert.That(section).Contains("| GitHub | read from a start date | read from a start date |\n");
    }

    /// <summary>The counts of every row but sprint 42's, as <c>query</c> prints them, with what each row rests on.</summary>
    private const string CountsWithCoverage =
        "SELECT sprint_id, population, coverage, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count, commit_predates_creation_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint WHERE sprint_id IS NOT '42' ORDER BY sprint_id IS NULL, population_position;";

    /// <summary>GitHub refuses its list of pull requests, so the host's read fails and the store holds none of them.</summary>
    private static void RefuseTheListOfPullRequests(PipelineHarness pipeline) =>
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.Forbidden));

    [Test]
    public async Task Under_a_start_date_a_second_table_with_no_issue_in_it_shows_zeros_and_nothing_is_said_of_what_it_rests_on()
    {
        // Owner decision D131. Pull requests are collected from Thursday 1 January, before sprint 41 began,
        // so the rows with no sprint are read in part. No issue was delivered between sprints: a count over
        // no issues rests on no source, and is 0.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        pipeline.Config["github"]!["collectFrom"] = "2026-01-01";

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, CountsWithCoverage)).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | attributed_issue_count | opened_by_delivery_issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | complete | 1 | 1 | 1 | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | complete | 1 | 1 | 1 | 1 | 1 | 1 | -72 | 1 | 0 | 0 |
            | NULL | delivered | partial | 0 | 0 | 0 | 0 | 0 | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | partial | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |

            """.ReplaceLineEndings("\n"));

        // The second table's offset line says there is none, and the notes on what an issue's pull requests
        // are follow it directly: no number of that table can be short, so no line says one may be.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            BetweenSprintsTableHead
            + "| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsExplained
            + "- Offset for the issues whose cycle starts with a brief visit: 1 has one, and the median offset is -72.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0. " + OffsetExplained
            + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: none has one, so there is no median.\n"
            + "- An issue's pull requests are");
    }

    [Test]
    public async Task While_the_host_could_not_be_read_a_row_with_no_issue_shows_zeros_beside_a_row_with_issues_that_reads_not_known()
    {
        // Owner decisions D125 and D131. One issue is delivered in sprint 41, with an ordinary start: two days
        // in Development. GitHub refuses its list, so whether the issue has a pull request is not known. No
        // cycle starts with a brief visit, and no issue was delivered between sprints: those rows are of no
        // issue, and every count in them is 0.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        FakeGitHub.For(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 6, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 7, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);
        RefuseTheListOfPullRequests(pipeline);

        // The run fails for the host, and has still derived and reported what the store holds.
        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, CountsWithCoverage)).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | attributed_issue_count | opened_by_delivery_issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | partial | 1 | NULL | NULL | NULL | NULL | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | partial | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |
            | NULL | delivered | partial | 0 | 0 | 0 | 0 | 0 | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | partial | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |

            """.ReplaceLineEndings("\n"));

        // The sprint has a row with an issue, so the line on what its rows rest on is there. The second table
        // has no issue, and nothing is said of what it rests on.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(
            "| All issues | 1 | not known | not known | not known | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsTableHead
            + "| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsExplained
            + "- Offset for the issues whose cycle starts with a brief visit: none has one, so there is no median. " + OffsetExplained
            + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: none has one, so there is no median.\n"
            + "- The sources of this evidence were not all read for this sprint: ");
        await Assert.That(section).DoesNotContain("were not all read for the issues delivered between sprints").And.DoesNotContain("So a number in the second table may be short");
    }

    [Test]
    public async Task While_the_host_could_not_be_read_a_sprint_with_no_issue_counted_shows_zeros_and_no_line_says_a_number_may_be_short()
    {
        // Owner decision D131, the case of the cross-ticket review. The one delivered issue is of a type left
        // out, and GitHub refuses its list. No row has an issue: every count is 0, none is "not known", and
        // no number can be short of what the host has.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        TurnOn(pipeline, FakeJira.IssueTypeStoryId);
        RefuseTheListOfPullRequests(pipeline);

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, CountsWithCoverage)).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | attributed_issue_count | opened_by_delivery_issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | partial | 0 | 0 | 0 | 0 | 0 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | partial | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |
            | NULL | delivered | partial | 0 | 0 | 0 | 0 | 0 | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | partial | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |

            """.ReplaceLineEndings("\n"));
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(
            "- Offset for the issues whose cycle starts with a brief visit: none has one, so there is no median. " + OffsetExplained
            + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: none has one, so there is no median.\n"
            + "- An issue's pull requests are");
        await Assert.That(section).DoesNotContain("not known", StringComparison.OrdinalIgnoreCase);
    }

    [Test]
    public async Task When_the_sprint_has_no_issue_and_is_read_in_part_the_line_on_the_second_table_stands_alone_and_the_table_of_what_was_read_says_why()
    {
        // Owner decisions D124 and D131. Pull requests are collected from Saturday 10 January, after sprint 41
        // began, so the sprint's rows are read in part. Nothing was delivered in the sprint: its rows show
        // zeros, and no line says a number of theirs may be short. FAKE-1 is delivered between the sprints;
        // its pull request, opened on the 16th, is collected.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-1");
        AddPullRequestWithOneCommit(github, 7311, "FAKE-1", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, CountsWithCoverage)).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | attributed_issue_count | opened_by_delivery_issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | partial | 0 | 0 | 0 | 0 | 0 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | partial | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |
            | NULL | delivered | partial | 1 | 1 | 1 | 1 | NULL | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | partial | 1 | 1 | 1 | 1 | NULL | 1 | -24 | 1 | NULL | NULL |

            """.ReplaceLineEndings("\n"));

        // The line on the second table follows the offset lines directly. It does not point to a line on the
        // sprint's rows, since there is none, and it says nothing of what the sprint's rows rest on. The
        // one reason is in the table of what was read, for both columns.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(
            "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours. First commit time before the first entry into a work status: 1; at the same moment: not known; after it: not known.\n"
            + BetweenSprintsSourcesNotAllRead
            + "- An issue's pull requests are");
        await Assert.That(section).DoesNotContain("were not all read for this sprint").And.Contains("| GitHub | read from a start date | read from a start date |\n");
    }

    [Test]
    public async Task An_issue_of_an_excluded_type_is_in_no_number_of_the_evidence_in_its_sprint_or_between_sprints_and_Jira_still_counts_it()
    {
        // Beside the defining case, two issues of the Spike type, each with a pull request of its own and a
        // cycle that starts with a brief visit: FAKE-2 is delivered in sprint 41, FAKE-3 between the sprints.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        TurnOn(pipeline, FakeIssueType.Spike.Id);
        AddIssueOfAnExcludedType(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));
        AddPullRequestWithOneCommit(github, 7311, "FAKE-2", opened: Local(2026, 1, 7, 9), authored: Local(2026, 1, 6, 12));
        AddIssueOfAnExcludedType(pipeline, "FAKE-3", firstWorkEntry: Local(2026, 1, 16, 12), delivered: Local(2026, 1, 19, 10, 15));
        AddPullRequestWithOneCommit(github, 7312, "FAKE-3", opened: Local(2026, 1, 15, 9), authored: Local(2026, 1, 14, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Neither is in a count or in a pair: the Spike type drops from the issues counted and from those
        // with a pull request alike. The sprint's rows are the defining case's alone.
        const string Populations = "SELECT sprint_id, population, issue_count, attributed_issue_count, first_commit_issue_count, pair_count, median_offset_hours FROM first_commit_evidence_per_sprint WHERE sprint_id IS NOT '42' ORDER BY sprint_id IS NULL, population_position;";
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Populations)).IsEqualTo(
            """
            | sprint_id | population | issue_count | attributed_issue_count | first_commit_issue_count | pair_count | median_offset_hours |
            | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | 1 | 1 | 1 | NULL | NULL |
            | 41 | brief start | 1 | 1 | 1 | 1 | -72 |
            | NULL | delivered | 0 | 0 | 0 | NULL | NULL |
            | NULL | brief start | 0 | 0 | 0 | 0 | NULL |

            """.ReplaceLineEndings("\n"));

        // The report says so where its numbers differ from Jira's: neither table's first row is of all
        // issues, a line says how many types are left out, and the second table is not said to hold every
        // issue delivered between sprints.
        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(SectionOf(report)).Contains(
            "| All issues but the types left out | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsTableHead
            + "| All issues but the types left out | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + "- Issues of the 1 issue type listed under excludedIssueTypeIds of firstCommitEvidence are in no table and in no number of this section. "
            + "Jira's own figures count them where the tool collects the type, which it does not for a sub-task, an epic or a type above epics: the number of delivered issues above, the footer's number of issues delivered between sprints and its number of delivered issues whose cycle starts with a brief visit can be larger than the tables' for that reason.\n"
            + "- The second table is of the issues delivered between sprint windows, in the whole store, but for the types left out: they are in no sprint's rows, and the table is the same in every sprint's report.\n"
            + "- Offset for the issues whose cycle starts with a brief visit: ");

        // Jira's own figures count both: two issues delivered in the sprint, both with a cycle that starts
        // with a brief visit, and one delivered between sprints.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline,
            "SELECT d.delivered_count, b.issue_count AS brief_start_count, q.delivered_between_sprints_count FROM delivered_per_sprint d JOIN cycle_starts_with_brief_visit_per_sprint b ON b.sprint_id = d.sprint_id CROSS JOIN data_quality q WHERE d.sprint_id = '41';")).IsEqualTo(
            """
            | delivered_count | brief_start_count | delivered_between_sprints_count |
            | --- | --- | --- |
            | 2 | 2 | 1 |

            """.ReplaceLineEndings("\n"));
        await Assert.That(report).Contains("\n- Issues delivered between sprints, in the whole store: 1\n");

        // The type is left out by its configured ID and by nothing else: with the list empty and a derive,
        // the same two issues are counted, each with its pair (24 and 48 hours before the first entry).
        TurnOn(pipeline);
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // With no type left out the rows are of all issues again, and no line speaks of types.
        var withEveryType = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(withEveryType).Contains(
            "| All issues | 2 | 2 | 2 | 2 | 1 | 0 | 0 |\n| Cycle starts with a brief visit | 2 | 2 | 2 | 2 | 1 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsTableHead
            + "| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n"
            + "\n"
            + BetweenSprintsExplained
            + "- Offset for the issues whose cycle starts with a brief visit: ");
        await Assert.That(withEveryType).DoesNotContain("types left out").And.DoesNotContain("excludedIssueTypeIds");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Populations)).IsEqualTo(
            """
            | sprint_id | population | issue_count | attributed_issue_count | first_commit_issue_count | pair_count | median_offset_hours |
            | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | 2 | 2 | 2 | NULL | NULL |
            | 41 | brief start | 2 | 2 | 2 | 2 | -48 |
            | NULL | delivered | 1 | 1 | 1 | NULL | NULL |
            | NULL | brief start | 1 | 1 | 1 | 1 | -48 |

            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Without_a_row_of_brief_starts_the_line_on_types_left_out_names_no_number_of_brief_starts()
    {
        // No status is listed for brief visits, so neither the tables nor the footer have brief starts. A
        // Spike is delivered in sprint 41 beside a story.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline, FakeIssueType.Spike.Id);
        FakeGitHub.For(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        AddIssueOfAnExcludedType(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        var report = await pipeline.ReadReportAsync(41);
        await Assert.That(report).DoesNotContain("whose cycle starts with a brief visit");
        await Assert.That(SectionOf(report)).Contains(
            "Jira's own figures count them where the tool collects the type, which it does not for a sub-task, an epic or a type above epics: "
            + "the number of delivered issues above and the footer's number of issues delivered between sprints can be larger than the tables' for that reason.\n");
    }

    [Test]
    public async Task With_two_issue_types_left_out_the_line_on_them_says_two()
    {
        // No issue here is of either type: the line is about what the setting lists, not about what was found.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        TurnOn(pipeline, FakeIssueType.Spike.Id, FakeIssueType.Epic.Id);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "| All issues but the types left out | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n").And.Contains(
            "\n- Issues of the 2 issue types listed under excludedIssueTypeIds of firstCommitEvidence are in no table and in no number of this section. ");
    }

    [Test]
    public async Task A_listed_type_that_the_tool_does_not_collect_is_in_no_figure_of_Jiras_either_and_the_line_on_types_does_not_say_that_Jira_counts_it()
    {
        // Beside the defining case, an epic that is done in sprint 41. The setting lists the epic type. The
        // tool collects no epic and no sub-task, so the epic is in no figure at all, Jira's own included.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        TurnOn(pipeline, FakeIssueType.Epic.Id);
        pipeline.Jira.AddIssue("FAKE-2", Local(2026, 1, 6, 9)).OfType(FakeIssueType.Epic).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 7, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Jira's own count is of the one story, as the tables' is: the type that is left out adds nothing
        // to it. The line says of which listed types Jira's figures can be larger, and of which they cannot.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT delivered_count FROM delivered_per_sprint WHERE sprint_id = '41';")).IsEqualTo("| delivered_count |\n| --- |\n| 1 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "| All issues but the types left out | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n").And.Contains(
            "- Issues of the 1 issue type listed under excludedIssueTypeIds of firstCommitEvidence are in no table and in no number of this section. "
            + "Jira's own figures count them where the tool collects the type, which it does not for a sub-task, an epic or a type above epics: the number of delivered issues above, the footer's number of issues delivered between sprints and its number of delivered issues whose cycle starts with a brief visit can be larger than the tables' for that reason.\n");
    }

    [Test]
    public async Task A_delivered_issue_without_a_pull_request_stays_in_the_count_and_a_brief_start_without_a_first_commit_time_is_in_no_pair()
    {
        // Beside the defining case, three issues delivered in sprint 41. FAKE-2's cycle starts with a brief
        // visit and no pull request holds its key. FAKE-3 and FAKE-4 are in Development from Wednesday 09:00
        // for two days, an ordinary start: FAKE-3 has no pull request, and FAKE-4 has one whose commit was
        // written two hours after it entered Development.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));
        foreach (var key in new[] { "FAKE-3", "FAKE-4" })
        {
            pipeline.Jira.AddIssue(key, Local(2026, 1, 6, 9)).AssignedTo(People.Two).InSprints(41)
                .Moved(Local(2026, 1, 7, 9), Workflow.Development)
                .Moved(Local(2026, 1, 9, 9), Workflow.Done);
        }

        AddPullRequestWithOneCommit(github, 7311, "FAKE-4", opened: Local(2026, 1, 7, 12), authored: Local(2026, 1, 7, 11));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // All four are counted, with or without a pull request. Of the two brief starts one has no first
        // commit time, so it has no offset: its first entry into a work status is not taken for one. The
        // ordinary start's commit lies after its entry and is in no count of the pairs (owner decision D125).
        await Assert.That(await HarnessSteps.QueryAsync(pipeline,
            "SELECT population, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count, commit_predates_creation_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position;")).IsEqualTo(
            """
            | population | issue_count | attributed_issue_count | opened_by_delivery_issue_count | first_commit_issue_count | commit_predates_creation_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | delivered | 4 | 2 | 2 | 2 | 1 | NULL | NULL | NULL | NULL | NULL |
            | brief start | 2 | 1 | 1 | 1 | 1 | 1 | -72 | 1 | 0 | 0 |

            """.ReplaceLineEndings("\n"));
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "| All issues | 4 | 2 | 2 | 2 | 1 | 0 | 0 |\n| Cycle starts with a brief visit | 2 | 1 | 1 | 1 | 1 | 0 | 0 |\n").And.Contains(
            "- Offset for the issues whose cycle starts with a brief visit: 1 has one, and the median offset is -72.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0. ");
    }

    [Test]
    public async Task A_commit_minutes_from_the_first_entry_is_counted_on_its_side_though_the_median_prints_as_zero()
    {
        // Owner decision D129. Two issues whose cycle starts with a brief visit on Thursday at noon. One's
        // commit was written one minute before that and the other's two minutes after. Each offset rounds to
        // 0.0 hours, and so does the median, half a minute after; neither commit is at the very moment of
        // the entry, and each is counted on the side it lies on.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-1", firstWorkEntry: Local(2026, 1, 8, 12), delivered: Local(2026, 1, 9, 15));
        AddPullRequestWithOneCommit(github, 7311, "FAKE-1", opened: Local(2026, 1, 8, 13), authored: Local(2026, 1, 8, 11, 59));
        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 8, 12), delivered: Local(2026, 1, 9, 15));
        AddPullRequestWithOneCommit(github, 7312, "FAKE-2", opened: Local(2026, 1, 8, 13), authored: Local(2026, 1, 8, 12, 2));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT pair_count, ROUND(median_offset_hours * 60, 6) AS median_offset_minutes, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'brief start';")).IsEqualTo(
            """
            | pair_count | median_offset_minutes | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- |
            | 2 | 0.5 | 1 | 0 | 1 |

            """.ReplaceLineEndings("\n"));
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "2 have one, and the median offset is 0.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 1. ");
    }

    [Test]
    [Arguments("count")]
    [Arguments("exclude")]
    public async Task No_Jira_figure_changes_for_the_populations_and_the_offsets_under_either_treatment_of_brief_visits(string treatment)
    {
        // The same store twice, with offsets on either side, an issue delivered between sprints and one of a
        // type left out: once with a pull request host and no evidence, once with the evidence turned on.
        await using var withoutEvidence = new PipelineHarness();
        await using var withEvidence = new PipelineHarness();
        foreach (var pipeline in new[] { withoutEvidence, withEvidence })
        {
            var github = AddOffsetsOnEitherSide(pipeline);
            pipeline.Jira.AddSprint42();
            TurnOn(pipeline, FakeIssueType.Spike.Id);
            AddIssueDeliveredBetweenSprints(pipeline, "FAKE-5");
            AddPullRequestWithOneCommit(github, 7321, "FAKE-5", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));
            AddIssueOfAnExcludedType(pipeline, "FAKE-6", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));
            AddPullRequestWithOneCommit(github, 7322, "FAKE-6", opened: Local(2026, 1, 7, 9), authored: Local(2026, 1, 6, 12));
            pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = treatment, ["cycleTime"] = treatment };
        }

        withoutEvidence.Config.Remove("firstCommitEvidence");

        await withoutEvidence.RunAllAsync(["run", "--sprint", "41"]);
        await withEvidence.RunAllAsync(["run", "--sprint", "41"]);

        // Every metric view there was before the evidence prints the same rows, the Spike among them, and
        // the report is the same but for the new section.
        string[] existing = [.. MetricViews.All.Except(MetricViews.OfTheFirstCommitEvidence).Order(StringComparer.Ordinal).Select(view => $"SELECT * FROM {view};")];
        var figures = await HarnessSteps.QueryAsync(withoutEvidence, existing);
        await Assert.That(await HarnessSteps.QueryAsync(withEvidence, existing)).IsEqualTo(figures);
        var report = await withEvidence.ReadReportAsync(41);
        await Assert.That(report.Replace("\n" + SectionOf(report), "", StringComparison.Ordinal)).IsEqualTo(await withoutEvidence.ReadReportAsync(41));

        // The comparison is of figures that are there: five issues delivered in the sprint, and the section itself.
        await Assert.That(figures).Contains("| 41 | Fake Sprint 41 |").And.Contains("| merge |");
        await Assert.That(await HarnessSteps.QueryAsync(withEvidence, "SELECT delivered_count FROM delivered_per_sprint WHERE sprint_id = '41';")).IsEqualTo("| delivered_count |\n| --- |\n| 5 |\n");
        await Assert.That(SectionOf(report)).Contains("| All issues but the types left out | 4 | 4 | 4 | 4 | 1 | 0 | 0 |\n").And.Contains("| All issues but the types left out | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n");
    }

    [Test]
    public async Task The_rows_and_the_offsets_show_numbers_of_issues_and_medians_and_no_issue_key_pull_request_number_or_commit()
    {
        // Offsets on either side in sprint 41, and an issue delivered between sprints: every row and both
        // offset lines have something to show.
        await using var pipeline = new PipelineHarness();
        var github = AddOffsetsOnEitherSide(pipeline);
        pipeline.Jira.AddSprint42();
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-5");
        AddPullRequestWithOneCommit(github, 7321, "FAKE-5", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var report = await pipeline.ReadReportAsync(41);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);

        // What is scanned holds the figures: both offset lines in the report, and in what query printed the
        // view's rows, those of the brief starts between sprints among them, with their pair.
        await Assert.That(report).Contains("4 have one, and the median offset is 1.5 hours.").And.Contains("between sprints whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours.");
        await Assert.That(queried).Contains("| commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |").And.Contains("| NULL | brief start | ");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT issue_count, pair_count, median_offset_hours FROM first_commit_evidence_per_sprint WHERE sprint_id IS NULL AND population = 'brief start';")).IsEqualTo(
            "| issue_count | pair_count | median_offset_hours |\n| --- | --- | --- |\n| 1 | 1 | -24 |\n");

        // No issue's key, no pull request's number, no commit and no moment of any one issue. Every such
        // moment but two is on a day strictly inside sprint 41 (the 6th to the 18th of January), and no such
        // day is written anywhere, in any form of a time. The other two are the first commit of the defining
        // case, on the day the sprint began, and the delivery between the sprints, on the day it ended: those
        // are looked for as the store writes a time and as the team's zone reads it.
        string[] notShown =
        [
            "FAKE-", .. github.PullRequests.Select(pullRequest => pullRequest.Number.ToString(CultureInfo.InvariantCulture)), .. github.Shas,
            .. Enumerable.Range(6, 13).Select(day => $"2026-01-{day.ToString("00", CultureInfo.InvariantCulture)}"),
            "2026-01-05T18:00", "2026-01-05 12:00", "2026-01-19T16:15", "2026-01-19 10:15",
        ];
        await Assert.That(github.PullRequests.Count).IsEqualTo(6);
        var shown = new[] { (Where: "the report", Text: report), (Where: "query", Text: queried) };
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
    }

    [Test]
    [Arguments("count", "4")]
    [Arguments("exclude", "0")]
    public async Task The_pairs_are_counted_by_the_side_of_the_first_entry_the_commit_lies_on_and_the_median_is_of_all_of_them_whatever_the_treatment(string treatment, string issuesWithACycleTime)
    {
        await using var pipeline = new PipelineHarness();
        AddOffsetsOnEitherSide(pipeline);
        pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = treatment, ["cycleTime"] = treatment };

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // All four cycles start with a brief visit, so under exclude none of the four has a cycle time. The
        // offsets below are the same either way: each is taken against the entry Jira recorded.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT COALESCE(SUM(issue_count), 0) AS issues_with_a_cycle_time FROM cycle_time_per_sprint_and_bucket WHERE sprint_id = '41';")).IsEqualTo(
            $"| issues_with_a_cycle_time |\n| --- |\n| {issuesWithACycleTime} |\n");

        // Offsets of -72, 0, 3 and 5 hours: one before, one at the same moment, two after. The median is the
        // mean of the two middle ones, 0 and 3. The counts are given for the brief-start issues and for no
        // others (owner decision D125).
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, OffsetsOfSprint41)).IsEqualTo(
            """
            | population | issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- |
            | delivered | 4 | NULL | NULL | NULL | NULL | NULL |
            | brief start | 4 | 4 | 1.5 | 1 | 1 | 2 |

            """.ReplaceLineEndings("\n"));
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "- Offset for the issues whose cycle starts with a brief visit: 4 have one, and the median offset is 1.5 hours. "
            + "First commit time before the first entry into a work status: 1; at the same moment: 1; after it: 2. "
            + OffsetExplained);
    }
}
