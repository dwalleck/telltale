using System.Net;
using System.Text.Json.Nodes;
using Telltale.Core.Secrets;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// What the first-commit evidence was read from, source by source (first-commit start, ticket 08; the spec's
/// "Report": mark sources not read or failed; owner decisions D124, D138 and D142): each pull request host,
/// the pull requests Jira lists for an issue and the commits it lists, for the reported sprint's rows and for
/// the rows of the issues delivered between sprints. The states are read as the owner reads them: in the
/// sprint report's last table and through the <c>query</c> command. Everything is invented.
/// </summary>
public class WhatWasReadTests
{
    /// <summary>Every source's state for sprint 41 and for the issues delivered between sprints, as <c>query</c> prints it.</summary>
    private const string Sources =
        "SELECT sprint_id, source, state FROM first_commit_source_per_sprint WHERE sprint_id IS NOT '42' ORDER BY sprint_id IS NULL, source_position;";

    private const string SourcesHead = "| sprint_id | source | state |\n| --- | --- | --- |\n";

    /// <summary>The heading and the head of the section's last table.</summary>
    private const string SourcesTableHead =
        "\n### What was read\n\n"
        + "| Source | This sprint's rows | Rows of the issues delivered between sprints |\n"
        + "| --- | --- | --- |\n";

    /// <summary>What the section says under that table in every report: what the table is, and what its two words for a source that was read mean.</summary>
    private const string SourcesExplained =
        "- The table says what each source of this section's numbers was when they were built. The first two tables, and the seventh and the eighth, rest on the pull request hosts and on the pull requests Jira lists among an issue's development links. "
        + "The third and the fourth rest on the commits Jira lists there as well, and so do the fifth and the sixth.\n"
        + "- \"Read\" is said of a host whose last read ended, went through every repository configured for it and ran with this evidence turned on, when no start date counts against the column's rows. "
        + "\"Held for every issue\" is said of the pull requests Jira lists, and of the commits it lists, when the store holds them for every issue in the column's rows as the issue is now, whatever became of the last read of them.\n";

    [Test]
    public async Task With_everything_read_the_table_says_so_of_each_source_for_the_sprint_and_for_the_issues_delivered_between_sprints()
    {
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Sources)).IsEqualTo(
            SourcesHead
            + "| 41 | github | read |\n"
            + "| 41 | jira development links | read |\n"
            + "| 41 | jira commit links | read |\n"
            + "| NULL | github | read |\n"
            + "| NULL | jira development links | read |\n"
            + "| NULL | jira commit links | read |\n");

        // The table is the section's last, and nothing follows its two notes: no source has anything to explain.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).EndsWith(
            SourcesTableHead
            + "| GitHub | read | read |\n"
            + "| Pull requests Jira lists | held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n"
            + "\n"
            + SourcesExplained);
    }

    [Test]
    public async Task Without_the_setting_the_view_has_no_row_and_the_report_no_table_of_what_was_read()
    {
        // Owner decisions D117 and D125. A pull request host is configured and read; the evidence is not turned on.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Config.Remove("firstCommitEvidence");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT COUNT(*) AS source_rows FROM first_commit_source_per_sprint;")).IsEqualTo("| source_rows |\n| --- |\n| 0 |\n");
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_issue_route")).IsEquivalentTo(new[] { 0L });
        await Assert.That(await pipeline.ReadReportAsync(41)).DoesNotContain("What was read").And.DoesNotContain(Heading);
    }

    /// <summary>What every row of all issues rests on, by sprint: the hosts and the pull request links, and the commits.</summary>
    private const string Coverages =
        "SELECT sprint_id, coverage, commit_link_coverage FROM first_commit_evidence_per_sprint WHERE population = 'delivered' ORDER BY sprint_id IS NULL, sprint_id;";

    private const string CoveragesHead = "| sprint_id | coverage | commit_link_coverage |\n| --- | --- | --- |\n";

    /// <summary>The line under the first two tables while the sprint's rows have an issue and do not rest on sources that were all read.</summary>
    private const string TheSprintsSourcesNotAllRead =
        "- The sources of this evidence were not all read for this sprint: the table under \"What was read\" says which, and why. "
        + "So a number here may be short of what the sources have, and \"not known\" stands where the store holds nothing: that is not a count of zero. "
        + "An issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n";

    /// <summary>The same line for the second table.</summary>
    private const string TheSecondTablesSourcesNotAllRead =
        "- The sources of this evidence were not all read for the issues delivered between sprints: the table under \"What was read\" says which, and why. "
        + "So a number in the second table may be short of what the sources have, and \"not known\" stands in it where the store holds nothing: that is not a count of zero. "
        + "In that table an issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n";

    /// <summary>The line under the third and the fourth table while the commits Jira lists are not held for every issue of a row with issues.</summary>
    private const string CommitsNotHeld = "- The commits Jira lists are not held for every issue as the issue is now: what Jira says of an issue's commits could not be read, or was not asked for since the issue was fetched or last changed. ";

    /// <summary>What that line goes on to say when the third table alone, the fourth alone, or both have an issue whose commits are not held.</summary>
    private const string TheThirdTableMayBeShort = "So a number in the third table may be short of what Jira has, and \"not known\" stands in it where the store holds nothing: that is not a count of zero. The first two tables do not rest on those commits.\n";
    private const string TheFourthTableMayBeShort = "So a number in the fourth table may be short of what Jira has, and \"not known\" stands in it where the store holds nothing: that is not a count of zero. The first two tables do not rest on those commits.\n";

    /// <summary>What the section says of how current the pull requests Jira lists are (owner decision D137), where they are held for every issue in the report's rows.</summary>
    private const string LinksAsOfTheLastChange =
        "- Jira's development links are as of each issue's last change in Jira: they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A pull request linked to an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: one linked after the issue's sprint has closed can wait for it.\n";

    /// <summary>The same of the commits Jira lists, where both are held for every issue in the report's rows.</summary>
    private const string CommitsAsOfTheLastChange =
        "- The commits Jira lists are as of each issue's last change in Jira, as its links to pull requests are: they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A commit that names an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: one made after the issue's sprint has closed can wait for it.\n";

    private static string NotHeldForEveryIssue(string what) =>
        $"- {what} are not held for every issue: for an issue in the column's rows Jira did not give them when it was asked, or they were not asked for since the issue was fetched or last changed, or since the configured repositories or a host's address changed. "
        + (what == "The pull requests Jira lists"
            ? "Such an issue makes read in part the rows of the sprint it was delivered in, or the rows of the issues delivered between sprints, and no other sprint's.\n"
            : "Such an issue makes read in part the numbers that rest on the commits, and those only in the rows of the sprint it was delivered in, or in the rows of the issues delivered between sprints.\n");

    /// <summary>
    /// Sprints 41 and 42 and three issues, each with one pull request that Jira lists for it and with that
    /// pull request's commit listed by Jira as well: FAKE-1 is delivered in sprint 41, FAKE-2 in sprint 42 and
    /// FAKE-3 in the half hour between the two.
    /// </summary>
    private static void AddAnIssueInEachSprintAndOneBetween(PipelineHarness pipeline)
    {
        pipeline.Jira.AddSprints41And42();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        pipeline.Jira.AddIssue("FAKE-2", Local(2026, 1, 19, 11)).AssignedTo(People.One).InSprints(42)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 22, 9), Workflow.Done);
        pipeline.Jira.AddIssue("FAKE-3", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 16, 9), Workflow.Development)
            .Moved(Local(2026, 1, 19, 10, 15), Workflow.Done);

        // Each pull request is opened, and its commit written, while its issue is in Development.
        foreach (var (number, day) in new[] { (1, 6), (2, 20), (3, 16) })
        {
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, day, 12)).Commit(Sha(number), authored: Local(2026, 1, day, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(number));
        }
    }

    /// <summary>Jira refuses what it lists of one kind (<c>pullrequest</c> or <c>repository</c>) for one issue, and answers for everything else.</summary>
    private static void RefuseTheDetailOf(PipelineHarness pipeline, string key, string dataType)
    {
        var id = pipeline.Jira.IdOf(key);
        pipeline.Jira.Handler.Override(
            HttpMethod.Get,
            FakeJira.DevelopmentDetailPath,
            request => request.Query["issueId"] == id && request.Query["dataType"] == dataType,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task An_issue_whose_pull_request_links_could_not_be_read_makes_read_in_part_the_rows_of_its_delivery_sprint_and_of_no_other()
    {
        // Owner decision D138. Jira refuses the pull requests it lists for FAKE-1, delivered in sprint 41.
        await using var pipeline = new PipelineHarness();
        AddAnIssueInEachSprintAndOneBetween(pipeline);
        RefuseTheDetailOf(pipeline, "FAKE-1", "pullrequest");

        // One issue whose links cannot be read is not a failed read (owner decision D140).
        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);
        await pipeline.RunAllAsync(["report", "--sprint", "42"]);

        // Over the whole store the links are read in part. Only sprint 41 has the issue: its rows are read
        // in part, and the rows of sprint 42 and of the issues delivered between sprints rest on a full
        // read. The commits were read for every issue, FAKE-1 too (owner decision D142).
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state FROM first_commit_source ORDER BY position")).ToArray())
            .IsEquivalentTo(new[] { "github: read", "jira development links: partial", "jira commit links: read" });
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(
            CoveragesHead
            + "| 41 | partial | complete |\n"
            + "| 42 | complete | complete |\n"
            + "| NULL | complete | complete |\n");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT sprint_id, state FROM first_commit_source_per_sprint WHERE source = 'jira development links' ORDER BY sprint_id IS NULL, sprint_id;")).IsEqualTo(
            "| sprint_id | state |\n| --- | --- |\n| 41 | partial |\n| 42 | read |\n| NULL | read |\n");

        // Sprint 41's report: the issue has no pull request that is known, which is not none. The second
        // table rests on a full read and no line says otherwise of it.
        var of41 = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(of41).Contains("| All issues | 1 | not known | not known | not known | not known | not known | not known |\n\n" + BetweenSprintsTableHead + "| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n");
        await Assert.That(of41).Contains(BetweenSprintsExplained + TheSprintsSourcesNotAllRead + "- An issue's pull requests are").And.DoesNotContain(TheSecondTablesSourcesNotAllRead);
        await Assert.That(of41).EndsWith(
            SourcesTableHead
            + "| GitHub | read | read |\n"
            + "| Pull requests Jira lists | not held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n"
            + "\n"
            + SourcesExplained
            + NotHeldForEveryIssue("The pull requests Jira lists"));

        // How current what Jira lists is, is said only of what is held for every issue in the report's
        // rows (owner decision D137): not of the pull requests here, and not of the commits either, whose
        // sentence says the same of the pull requests.
        await Assert.That(of41).DoesNotContain("as of each issue's last change");

        // Sprint 42's report says nothing of it: every count there is a count, and both notes are there.
        var of42 = SectionOf(await pipeline.ReadReportAsync(42));
        await Assert.That(of42).Contains("| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n\n" + BetweenSprintsTableHead + "| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n");
        await Assert.That(of42).DoesNotContain("were not all read").And.DoesNotContain("not known", StringComparison.OrdinalIgnoreCase);
        await Assert.That(of42).Contains(LinksAsOfTheLastChange).And.Contains(CommitsAsOfTheLastChange);
        await Assert.That(of42).EndsWith(
            "| Pull requests Jira lists | held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n"
            + "\n"
            + SourcesExplained);
    }

    [Test]
    public async Task An_issue_delivered_between_sprints_whose_pull_request_links_could_not_be_read_makes_read_in_part_the_second_table_in_every_sprints_report_and_no_sprints_rows()
    {
        // Owner decision D138. Jira refuses the pull requests it lists for FAKE-3, delivered between the sprints.
        await using var pipeline = new PipelineHarness();
        AddAnIssueInEachSprintAndOneBetween(pipeline);
        RefuseTheDetailOf(pipeline, "FAKE-3", "pullrequest");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);
        await pipeline.RunAllAsync(["report", "--sprint", "42"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(
            CoveragesHead
            + "| 41 | complete | complete |\n"
            + "| 42 | complete | complete |\n"
            + "| NULL | partial | complete |\n");

        // Each sprint's own rows are counts, and each report says of the second table alone that it may be short.
        foreach (var sprint in new[] { 41, 42 })
        {
            var section = SectionOf(await pipeline.ReadReportAsync(sprint));
            await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n\n" + BetweenSprintsTableHead + "| All issues | 1 | not known | not known | not known | not known | not known | not known |\n");
            await Assert.That(section).Contains(BetweenSprintsExplained + TheSecondTablesSourcesNotAllRead + "- An issue's pull requests are").And.DoesNotContain(TheSprintsSourcesNotAllRead);
            await Assert.That(section).EndsWith(
                "| Pull requests Jira lists | held for every issue | not held for every issue |\n"
                + "| Commits Jira lists | held for every issue | held for every issue |\n"
                + "\n"
                + SourcesExplained
                + NotHeldForEveryIssue("The pull requests Jira lists"));
        }
    }

    [Test]
    [Arguments("FAKE-1", "| 41 | complete | partial |\n| 42 | complete | complete |\n| NULL | complete | complete |\n", "not held for every issue | held for every issue", false)]
    [Arguments("FAKE-3", "| 41 | complete | complete |\n| 42 | complete | complete |\n| NULL | complete | partial |\n", "held for every issue | not held for every issue", true)]
    public async Task An_issue_whose_commits_could_not_be_read_makes_read_in_part_only_the_numbers_of_the_commits_and_only_for_the_rows_it_is_delivered_in(string issue, string coverages, string cells, bool inSprint42sReportToo)
    {
        // Owner decisions D138 and D142. Jira refuses the commits it lists for one issue: FAKE-1, delivered in
        // sprint 41, or FAKE-3, delivered between the sprints. Its pull request links are read.
        await using var pipeline = new PipelineHarness();
        AddAnIssueInEachSprintAndOneBetween(pipeline);
        RefuseTheDetailOf(pipeline, issue, "repository");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);
        await pipeline.RunAllAsync(["report", "--sprint", "42"]);

        // The first two tables rest on a full read everywhere. The numbers of the commits are read in part
        // only where the issue is.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(CoveragesHead + coverages);
        var of41 = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(of41).DoesNotContain("were not all read").And.Contains(CommitsNotHeld + (inSprint42sReportToo ? TheFourthTableMayBeShort : TheThirdTableMayBeShort));
        await Assert.That(of41).EndsWith(
            "| Pull requests Jira lists | held for every issue | held for every issue |\n"
            + $"| Commits Jira lists | {cells} |\n"
            + "\n"
            + SourcesExplained
            + NotHeldForEveryIssue("The commits Jira lists"));

        // The pull requests Jira lists are held for every issue, and the report says how current they are;
        // of the commits it does not say so while one issue's are not held.
        await Assert.That(of41).Contains(LinksAsOfTheLastChange).And.DoesNotContain(CommitsAsOfTheLastChange);

        // Sprint 42's report says it of the commits only when the issue is one delivered between sprints,
        // whose rows are in every report.
        var of42 = SectionOf(await pipeline.ReadReportAsync(42));
        await Assert.That(of42.Contains(CommitsAsOfTheLastChange, StringComparison.Ordinal)).IsEqualTo(!inSprint42sReportToo);
        await Assert.That(of42.Contains(CommitsNotHeld, StringComparison.Ordinal)).IsEqualTo(inSprint42sReportToo);
        await Assert.That(of42).Contains(inSprint42sReportToo
            ? "| Commits Jira lists | held for every issue | not held for every issue |\n"
            : "| Commits Jira lists | held for every issue | held for every issue |\n");
    }

    [Test]
    public async Task Under_a_start_date_the_report_still_says_how_current_Jiras_links_are_since_they_are_held_for_every_issue()
    {
        // Owner decisions D124 and D137. Pull requests are collected from Saturday 10 January, after sprint
        // 41 began, so every row of the section is read in part. That is the host's state. Jira's links
        // were read for every issue, and the report says as of when they are.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 12, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(CoveragesHead + "| 41 | partial | complete |\n| NULL | partial | complete |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(
            "| GitHub | read from a start date | read from a start date |\n"
            + "| Pull requests Jira lists | held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n");
        await Assert.That(section).Contains("since none of them is chosen over another.\n" + LinksAsOfTheLastChange + "- A first commit time before the issue was created").And.Contains(CommitsAsOfTheLastChange);
    }

    [Test]
    public async Task A_host_that_is_configured_and_was_never_read_is_named_as_not_read_yet_beside_a_host_that_was_read()
    {
        // Azure DevOps alone at first, with the defining case's two pull requests. GitHub is then configured,
        // and its token is not in the secret store: the sync stops before it asks anything of any host, so
        // the store is as the last collection left it and holds nothing of GitHub.
        await using var pipeline = new PipelineHarness();
        AddDefiningCaseOnAzureDevOps(pipeline);
        pipeline.Secrets.Remove(SecretName.GitHubToken);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        FakeGitHub.For(pipeline);

        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // The hosts are listed as they are configured. GitHub's pull requests may hold more for the issue:
        // the row is read in part, and the pair it has is of what Azure DevOps gave. The links Jira lists
        // were matched while GitHub was not configured, so they are held for no issue until they are read
        // again (final review, finding 24): the sprint's rows are read in part for that too.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Sources)).IsEqualTo(
            SourcesHead
            + "| 41 | github | not read |\n"
            + "| 41 | ado | read |\n"
            + "| 41 | jira development links | partial |\n"
            + "| 41 | jira commit links | read |\n"
            + "| NULL | github | not read |\n"
            + "| NULL | ado | read |\n"
            + "| NULL | jira development links | read |\n"
            + "| NULL | jira commit links | read |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 1 | not known | not known |\n").And.Contains(TheSprintsSourcesNotAllRead);
        await Assert.That(section).EndsWith(
            SourcesTableHead
            + "| GitHub | not read yet | not read yet |\n"
            + "| Azure DevOps | read | read |\n"
            + "| Pull requests Jira lists | not held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n"
            + "\n"
            + SourcesExplained
            + "- GitHub is not read yet: it is configured, and no read of it has ended or failed.\n"
            + NotHeldForEveryIssue("The pull requests Jira lists"));
    }

    private const string ReadInPart = " is read in part: its last read ran without this evidence turned on, or did not go through a repository that is configured now. Run sync to read what is missing.\n";

    [Test]
    public async Task A_host_whose_last_read_did_not_go_through_a_repository_that_is_configured_now_is_named_as_read_in_part()
    {
        // The defining case on Azure DevOps, read whole. A second repository is then added to the
        // configuration, and the figures are derived again without a sync.
        await using var pipeline = new PipelineHarness();
        var ado = AddDefiningCaseOnAzureDevOps(pipeline);
        pipeline.Secrets.Remove(SecretName.GitHubToken);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| Azure DevOps | read | read |\n").And.DoesNotContain("read in part");

        ado.AddOtherRepository();
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 1 | not known | not known |\n").And.Contains(TheSprintsSourcesNotAllRead);
        // The links Jira lists were matched against the old list of repositories, so they are held for no
        // issue until they are read again (final review, finding 24).
        await Assert.That(section).Contains("| Azure DevOps | read in part | read in part |\n").And.EndsWith("- Azure DevOps" + ReadInPart + NotHeldForEveryIssue("The pull requests Jira lists"));

        // The sync the note names reads it, and the host is read again.
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| Azure DevOps | read | read |\n").And.DoesNotContain("read in part").And.DoesNotContain("were not all read");
    }

    [Test]
    public async Task A_host_read_in_part_is_named_also_when_the_sprint_has_no_issue_and_only_the_second_table_has_one()
    {
        // Nothing is delivered in sprint 41; FAKE-1 is delivered between the sprints, with a pull request
        // from a branch with its key. A repository is then added to GitHub's list in the configuration, and
        // the figures are derived again without a sync: GitHub's last read did not go through it.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-1");
        AddPullRequestWithOneCommit(github, 7311, "FAKE-1", opened: Local(2026, 1, 16, 10), authored: Local(2026, 1, 15, 12));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        ((JsonArray)pipeline.Config["github"]!["repositories"]!).Add("fake-org/fake-added-later");

        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // The sprint's rows have no issue, so no line speaks of them; the second table has one, and its
        // line points to the table that names the host and says what its last read lacked.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state FROM first_commit_source WHERE source = 'github'")).ToArray()).IsEquivalentTo(new[] { "github: partial" });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).DoesNotContain("were not all read for this sprint").And.Contains(TheSecondTablesSourcesNotAllRead + "- An issue's pull requests are");
        await Assert.That(section).Contains("| GitHub | read in part | read in part |\n").And.Contains("- GitHub" + ReadInPart);
    }

    private const string TheLastReadOfThePullRequestsFailed =
        "- The pull requests Jira lists: their last read failed, and the command that read them said how. That is said of the whole store. "
        + "The table says for which rows they are not held for every issue: only those rows are read in part for it.\n";

    [Test]
    public async Task A_failed_read_of_what_Jira_lists_marks_at_every_sync_only_the_sprint_whose_issues_are_not_held()
    {
        // Owner decision D138, the case of the ticket's review. The first run reads everything: FAKE-1 is
        // delivered in sprint 41 and what Jira lists for it is held. Three more issues are then delivered in
        // sprint 42, and what Jira says of the pull requests it lists for them cannot be read. Nothing of
        // sprint 41 changes at any point.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        FakeIssue DeliveredInSprint42(int number) => pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 19, 11)).AssignedTo(People.One).InSprints(42)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 22, 9), Workflow.Done);
        var unreadable = new HashSet<string>();
        foreach (var number in new[] { 2, 3, 4 })
        {
            unreadable.Add(DeliveredInSprint42(number).Id);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 20, 12)).Commit(Sha(number), authored: Local(2026, 1, 20, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        pipeline.Jira.Handler.Override(
            HttpMethod.Get,
            FakeJira.DevelopmentDetailPath,
            request => unreadable.Contains(request.Query["issueId"]) && request.Query["dataType"] == "pullrequest",
            StubHttpHandler.Json("""{"errors":[],"detail":[]}"""));

        // Sync 1: the third failure in a row stops the read of the pull requests. Sync 2: three issues are
        // asked about and none is answered (owner decision D140). Both are failed reads. Sync 3: one more
        // issue is delivered in sprint 42, and Jira lists a pull request for it, which it gives, so the read
        // ends (an issue for which Jira listed nothing would be neither asked nor answered for its pull
        // requests, owner decision D153). Sync 4: nothing changed, the three are asked about again, and the
        // read has failed again.
        foreach (var (sync, failed) in new[] { (1, true), (2, true), (3, false), (4, true) })
        {
            if (sync == 3)
            {
                DeliveredInSprint42(5);
                github.AddPullRequest(7405, Accounts.AuthorOne, Local(2026, 1, 20, 12)).Commit(Sha(5), authored: Local(2026, 1, 20, 10));
                pipeline.Jira.LinkPullRequest("FAKE-5", FakeGitHub.PullRequestWebUrl(7405));
            }

            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(failed ? 1 : 0);
            await pipeline.RunAllAsync(["report", "--sprint", "42"]);
            await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state FROM first_commit_source ORDER BY position")).ToArray())
                .IsEquivalentTo(new[] { "github: read", failed ? "jira development links: failed read" : "jira development links: partial", "jira commit links: read" });

            // Sprint 41's rows rest on its own issue, whose links are held as it is now: at every sync they
            // are counts, whatever became of the last read. Sprint 42 has the issues that are not held.
            await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(CoveragesHead + "| 41 | complete | complete |\n| 42 | partial | complete |\n| NULL | complete | complete |\n");
            var of41 = SectionOf(await pipeline.ReadReportAsync(41));
            await Assert.That(of41).Contains("| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n").And.DoesNotContain("were not all read").And.DoesNotContain("not known", StringComparison.OrdinalIgnoreCase).And.DoesNotContain("| not held for every issue");
            await Assert.That(of41).Contains(LinksAsOfTheLastChange);

            // The report still says that the last read failed, while it did, and says of what: the whole
            // store. No sentence of sprint 41's report says its rows are read in part.
            await Assert.That(of41).EndsWith(
                SourcesTableHead
                + "| GitHub | read | read |\n"
                + "| Pull requests Jira lists | held for every issue | held for every issue |\n"
                + "| Commits Jira lists | held for every issue | held for every issue |\n"
                + "\n"
                + SourcesExplained
                + (failed ? TheLastReadOfThePullRequestsFailed : ""));

            // Sprint 42's report says of its own rows that the pull requests are not held for every issue.
            var of42 = SectionOf(await pipeline.ReadReportAsync(42));
            await Assert.That(of42).Contains(TheSprintsSourcesNotAllRead).And.Contains("| Pull requests Jira lists | not held for every issue | held for every issue |\n");
            await Assert.That(of42).EndsWith(SourcesExplained + NotHeldForEveryIssue("The pull requests Jira lists") + (failed ? TheLastReadOfThePullRequestsFailed : ""));
        }
    }

    [Test]
    public async Task A_failed_read_of_both_kinds_says_so_of_each_and_what_each_makes_read_in_part()
    {
        // Three issues delivered in sprint 41, and the endpoint is gone: the third refusal in a row stops
        // the read, which is a failed read of both kinds. No issue is held.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        TurnOn(pipeline);
        FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        }

        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true, StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.NotFound));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        // The command says what a report says from here on, and the report says it.
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).EndsWith(
            "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.\n");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(CoveragesHead + "| 41 | partial | partial |\n| 42 | complete | complete |\n| NULL | complete | complete |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 3 | not known | not known | not known | not known | not known | not known |\n").And.Contains(TheSprintsSourcesNotAllRead);
        await Assert.That(section).DoesNotContain("as of each issue's last change");
        await Assert.That(section).EndsWith(
            SourcesTableHead
            + "| GitHub | read | read |\n"
            + "| Pull requests Jira lists | not held for every issue | held for every issue |\n"
            + "| Commits Jira lists | not held for every issue | held for every issue |\n"
            + "\n"
            + SourcesExplained
            + NotHeldForEveryIssue("The pull requests Jira lists")
            + TheLastReadOfThePullRequestsFailed
            + NotHeldForEveryIssue("The commits Jira lists")
            + "- The commits Jira lists: their last read failed, and the command that read them said how. That is said of the whole store. "
            + "The table says for which rows they are not held for every issue: only the numbers that rest on the commits, in those rows, are read in part for it.\n");
    }

    [Test]
    public async Task What_Jira_lists_is_named_as_not_read_yet_while_no_read_of_it_was_ever_stored()
    {
        // A store with a sprint and no issue, filled without the evidence. The evidence is then turned on and
        // the figures derived without a sync: Jira's links were never asked for.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        FakeGitHub.For(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        TurnOn(pipeline);

        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // GitHub's last read ran without the evidence. No row has an issue: every count is 0, and no line
        // says a number may be short.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n").And.DoesNotContain("were not all read").And.DoesNotContain("not known", StringComparison.OrdinalIgnoreCase);
        await Assert.That(section).EndsWith(
            SourcesTableHead
            + "| GitHub | read in part | read in part |\n"
            + "| Pull requests Jira lists | held for every issue | held for every issue |\n"
            + "| Commits Jira lists | held for every issue | held for every issue |\n"
            + "\n"
            + SourcesExplained
            + "- GitHub" + ReadInPart
            + "- The pull requests Jira lists are not read yet: no read of them has ended or failed. The table says for which rows that leaves an issue without them.\n"
            + "- The commits Jira lists are not read yet: no read of them has ended or failed. The table says for which rows that leaves an issue without them.\n");
    }

    [Test]
    public async Task While_the_configured_repositories_differ_from_those_the_links_were_matched_against_the_pull_requests_Jira_lists_are_held_for_no_issue()
    {
        // Everything read, with an issue in each sprint and one between them. A repository is then added to
        // GitHub's list, and the figures are derived again without a sync: the stored links were matched
        // against the old list, under which a link into the new repository was one outside the configured
        // repositories, so they say nothing of the list as it is now (PullRequestAddresses.Scope).
        await using var pipeline = new PipelineHarness();
        AddAnIssueInEachSprintAndOneBetween(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| Pull requests Jira lists | held for every issue | held for every issue |\n").And.Contains(LinksAsOfTheLastChange);
        ((JsonArray)pipeline.Config["github"]!["repositories"]!).Add("fake-org/fake-added-later");

        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // Held for no issue, in every sprint's rows; the note says what that can come of, and nothing says
        // how current links are that are held for no issue.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT sprint_id, state, source_state FROM first_commit_source_per_sprint WHERE source = 'jira development links' ORDER BY sprint_id IS NULL, sprint_id;"))
            .IsEqualTo("| sprint_id | state | source_state |\n| --- | --- | --- |\n| 41 | partial | partial |\n| 42 | partial | partial |\n| NULL | partial | partial |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| Pull requests Jira lists | not held for every issue | not held for every issue |\n").And.Contains(NotHeldForEveryIssue("The pull requests Jira lists"));
        await Assert.That(section).DoesNotContain("as of each issue's last change");

        // The next sync reads the links again under the list as it is now: they are held for every issue again.
        pipeline.Jira.Handler.On(HttpMethod.Get, "/api/v3/repos/fake-org/fake-added-later/pulls", StubHttpHandler.Json("[]"));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var afterTheSync = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(afterTheSync).Contains("| Pull requests Jira lists | held for every issue | held for every issue |\n").And.Contains(LinksAsOfTheLastChange);
    }

    [Test]
    public async Task Nothing_says_how_current_Jiras_links_are_while_they_were_never_read_and_no_row_has_an_issue()
    {
        // A store with a sprint and no issue, filled without the evidence; the evidence is then turned on and
        // the figures derived without a sync. Every column reads "held for every issue" of rows with no issue.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        FakeGitHub.For(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        TurnOn(pipeline);

        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // Neither kind was ever read, so nothing is said of when what is held of them was read.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("- The pull requests Jira lists are not read yet:").And.Contains("- The commits Jira lists are not read yet:");
        await Assert.That(section).DoesNotContain(LinksAsOfTheLastChange).And.DoesNotContain(CommitsAsOfTheLastChange);
    }

    [Test]
    public async Task Nothing_says_how_current_Jiras_links_are_after_a_failed_read_that_left_no_issue_held_while_no_row_has_an_issue()
    {
        // Three issues of sprint 41 that are not delivered, so in no row; the endpoint is gone, and the read
        // of both kinds fails with none of them held.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41).Moved(Local(2026, 1, 6, 9), Workflow.Development);
        }

        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true, StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.NotFound));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n").And.Contains(TheLastReadOfThePullRequestsFailed);
        await Assert.That(section).DoesNotContain(LinksAsOfTheLastChange).And.DoesNotContain(CommitsAsOfTheLastChange);
    }

    private const string BothCommitTablesMayBeShort = "So a number in the third and the fourth table may be short of what Jira has, and \"not known\" stands in them where the store holds nothing: that is not a count of zero. The first two tables do not rest on those commits.\n";

    [Test]
    public async Task While_the_commits_are_not_held_for_an_issue_of_the_sprint_and_one_delivered_between_sprints_the_line_names_both_tables()
    {
        // Known before the final review, item 3. Jira refuses the commits it lists for FAKE-1, delivered in
        // sprint 41, and for FAKE-3, delivered between the sprints; two issues are those issues' failure.
        await using var pipeline = new PipelineHarness();
        AddAnIssueInEachSprintAndOneBetween(pipeline);
        RefuseTheDetailOf(pipeline, "FAKE-1", "repository");
        RefuseTheDetailOf(pipeline, "FAKE-3", "repository");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Coverages)).IsEqualTo(CoveragesHead + "| 41 | complete | partial |\n| 42 | complete | complete |\n| NULL | complete | partial |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(CommitsNotHeld + BothCommitTablesMayBeShort);
        await Assert.That(section).DoesNotContain(TheThirdTableMayBeShort).And.DoesNotContain(TheFourthTableMayBeShort);
    }

    private const string TheCommitTablesRestOnTheHostsToo =
        "- Where a host or the pull requests Jira lists were not read in full (the table under \"What was read\"), a number in the third and the fourth table may be short of what the sources have too, and \"not known\" stands where the store holds nothing: that is not a count of zero.\n";

    [Test]
    public async Task While_a_host_was_not_read_in_full_the_commit_tables_say_that_not_known_may_stand_in_them_and_otherwise_nothing_says_not_known()
    {
        // Final review, finding 10. Everything is read at first: no line under the third and the fourth table
        // speaks of a number that is not known. Then GitHub's next read fails: the rows of sprint 41 are read
        // in part, and so are the numbers of the commits, which rest on the hosts as well.
        await using var pipeline = new PipelineHarness();
        AddAnIssueInEachSprintAndOneBetween(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("not known", StringComparison.OrdinalIgnoreCase);

        pipeline.Jira.Handler.Override(HttpMethod.Get, "/api/v3/repos/fake-org/fake-sample/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.BadRequest));
        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| GitHub | last read failed | last read failed |\n").And.Contains(TheCommitTablesRestOnTheHostsToo);
        await Assert.That(section).DoesNotContain(CommitsNotHeld);
    }
}
