using System.Net;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// What the numbers of the first-commit evidence rest on (first-commit start, ticket 02; owner decisions D124
/// and D125): a number that rests on a host that was not read is "not known" and never 0, and a host whose
/// pull requests are collected from a start date counts as read in part for a sprint that began before it.
/// The fixture is <see cref="AddDefiningCase"/>.
/// </summary>
public class FirstCommitCoverageTests
{
    private const string Coverage =
        """
        SELECT population, coverage, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count,
               commit_predates_creation_issue_count, pair_count, median_offset_hours
        FROM first_commit_evidence_per_sprint
        WHERE sprint_id = '41'
        ORDER BY population_position
        """;

    private const string NotEverythingIsInTheStore =
        "- The sources of this evidence were not all read for this sprint: the table under \"What was read\" says which, and why. "
        + "So a number here may be short of what the sources have, and \"not known\" stands where the store holds nothing: that is not a count of zero. "
        + "An issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n";

    /// <summary>The head of the table of what was read, the section's last, and the two notes that every report has under it.</summary>
    private const string WhatWasRead =
        "\n### What was read\n\n"
        + "| Source | This sprint's rows | Rows of the issues delivered between sprints |\n"
        + "| --- | --- | --- |\n";

    [Test]
    public async Task While_the_host_could_not_be_read_a_number_the_store_cannot_give_is_not_known_and_never_zero()
    {
        // GitHub refuses its list of pull requests, so the store holds none. The issue is delivered all the
        // same, and so is a second one, in the half hour between sprint 41 and sprint 42.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.Forbidden));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The run fails for the host, and has still derived and reported what the store holds.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state FROM first_commit_source ORDER BY position")).ToArray()).IsEquivalentTo(new[] { "github: failed read", "jira development links: read", "jira commit links: read" });

        // The number of issues is Jira's and is a count. Whether one has a pull request is not known.
        await Assert.That((await pipeline.QueryAsync<(string, string, long, long?, long?, long?, long?, long?, double?)>(Coverage)).ToArray()).IsEquivalentTo(new (string, string, long, long?, long?, long?, long?, long?, double?)[]
        {
            ("delivered", "partial", 1, null, null, null, null, null, null),
            ("brief start", "partial", 1, null, null, null, null, null, null),
        });
        // Both tables, both offset lines and both lines on what the tables rest on, in their order. A row
        // with no issue in it would show zeros and have no such line (owner decision D131): that is in
        // FirstCommitByDeliverySprintTests.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "| All issues | 1 | not known | not known | not known | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 1 | not known | not known | not known | not known | not known | not known |\n"
            + "\n"
            + BetweenSprintsTableHead
            + "| All issues | 1 | not known | not known | not known | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 1 | not known | not known | not known | not known | not known | not known |\n"
            + "\n"
            + BetweenSprintsExplained
            + "- Offset for the issues whose cycle starts with a brief visit: it is not known how many have one, so no median is given. " + OffsetExplained
            + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: it is not known how many have one, so no median is given.\n"
            + NotEverythingIsInTheStore
            + BetweenSprintsSourcesNotAllRead
            + "- An issue's pull requests are");

        // Which source it is, and that Jira's own two were read, is in the section's last table.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            WhatWasRead
            + "| GitHub | last read failed | last read failed |\n"
            + "| Pull requests Jira lists | held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n").And.EndsWith(
            "- GitHub's last read failed: GitHub could not be read when pull requests were last collected. The store holds what that read had read whole before it stopped and, of the pull requests it did not write, what earlier reads brought in; a pull request it stored as one whose commits could not be read is held without them, also when an earlier read had them.\n");
    }

    [Test]
    public async Task A_host_collected_from_a_start_date_is_read_in_part_for_a_sprint_that_began_before_it_and_the_pair_is_of_the_first_pull_request_collected()
    {
        // Owner decision D124. Pull requests are collected from Saturday 10 January: the abandoned first
        // attempt was last updated on Wednesday the 7th and is not collected. The merged one got a review on
        // Monday the 12th and is.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 12, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The host was read, and sprint 41 began before the start date: the row is partial. The pair is still
        // given, from the pull request that was collected: its first commit, on Wednesday at 10:00, is 26
        // hours before the first entry into a work status, and after the issue was created.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state || ', from ' || collect_from FROM first_commit_source WHERE source = 'github'")).ToArray()).IsEquivalentTo(new[] { "github: read, from 2026-01-10T00:00:00.000Z" });
        await Assert.That((await pipeline.QueryAsync<(string, string, long, long?, long?, long?, long?, long?, double?)>(Coverage)).ToArray()).IsEquivalentTo(new (string, string, long, long?, long?, long?, long?, long?, double?)[]
        {
            ("delivered", "partial", 1, 1, 1, 1, null, null, null),
            ("brief start", "partial", 1, 1, 1, 1, null, 1, -26d),
        });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | not known | not known | not known |\n");
        await Assert.That(section).Contains("1 has one, and the median offset is -26.0 hours. First commit time before the first entry into a work status: 1; at the same moment: not known; after it: not known.");
        await Assert.That(section).Contains(NotEverythingIsInTheStore);

        // The last table says which source and why. The start date counts against the issues delivered
        // between sprints too, whichever sprint's report this is.
        await Assert.That(section).Contains(WhatWasRead + "| GitHub | read from a start date | read from a start date |\n").And.EndsWith(
            "- GitHub is read from a start date: its pull requests are collected from a start date (collectFrom), and one last updated before it is not collected. "
            + "That counts against a sprint that began before the date, and against the issues delivered between sprints in every sprint's report: no sprint that began after the date says of them that their pull requests are all in the store.\n");
    }
}
