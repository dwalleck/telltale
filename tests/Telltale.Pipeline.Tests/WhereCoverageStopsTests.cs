using System.Net;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Where the first-commit evidence stops (first-commit start, ticket 08; the spec's "Report"): why a delivered
/// issue has no first commit time, in one of the spec's eight reasons, and by which route a pull request
/// names an issue. The figures are read as the owner reads them: in the sprint report and through the
/// <c>query</c> command. Everything is invented; the synthetic host is <see cref="FakeGitHub"/>.
/// </summary>
public class WhereCoverageStopsTests
{
    /// <summary>The counts by reason, as the view names them.</summary>
    private const string ReasonColumns =
        "issue_count, no_first_commit_issue_count, no_match_issue_count, no_match_search_incomplete_issue_count, outside_scope_issue_count, candidate_only_issue_count, "
        + "conflicting_attribution_issue_count, post_delivery_only_issue_count, ambiguous_first_pr_issue_count, missing_history_issue_count, unusable_date_issue_count";

    /// <summary>The reasons of sprint 41 for both populations, as the owner asks for them with the <c>query</c> command.</summary>
    private const string Reasons = "SELECT population, " + ReasonColumns + " FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position;";

    /// <summary>The same for all issues alone.</summary>
    private const string ReasonsOfAllIssues = "SELECT population, " + ReasonColumns + " FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered';";

    /// <summary>The same for sprint 41 and for the issues delivered between sprints.</summary>
    private const string ReasonsWithThoseBetweenSprints =
        "SELECT sprint_id, population, " + ReasonColumns + " FROM first_commit_evidence_per_sprint WHERE sprint_id IS NOT '42' ORDER BY sprint_id IS NULL, population_position;";

    private const string ReasonsHead =
        "| population | issue_count | no_first_commit_issue_count | no_match_issue_count | no_match_search_incomplete_issue_count | outside_scope_issue_count | candidate_only_issue_count | "
        + "conflicting_attribution_issue_count | post_delivery_only_issue_count | ambiguous_first_pr_issue_count | missing_history_issue_count | unusable_date_issue_count |\n"
        + "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |\n";

    private const string ReasonsWithThoseBetweenSprintsHead =
        "| sprint_id | population | issue_count | no_first_commit_issue_count | no_match_issue_count | no_match_search_incomplete_issue_count | outside_scope_issue_count | candidate_only_issue_count | "
        + "conflicting_attribution_issue_count | post_delivery_only_issue_count | ambiguous_first_pr_issue_count | missing_history_issue_count | unusable_date_issue_count |\n"
        + "| --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |\n";

    /// <summary>The head of the section's fifth table: why an issue delivered in the sprint has no first commit time.</summary>
    private const string ReasonsTableHead =
        "| Delivered in this sprint | Without a first commit time | No match | No match, search not complete | Outside scope | Candidate only | Conflicting attribution | Opened after the delivery only | First pull request ambiguous | History missing | No usable date |\n"
        + "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n";

    /// <summary>The head of the sixth table: the same for the issues delivered between sprints.</summary>
    private const string ReasonsBetweenSprintsTableHead =
        "| Delivered between sprints, in the whole store | Without a first commit time | No match | No match, search not complete | Outside scope | Candidate only | Conflicting attribution | Opened after the delivery only | First pull request ambiguous | History missing | No usable date |\n"
        + "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n";

    /// <summary>What the section says of the fifth and the sixth table in every report: what they count, and each reason in the spec's order.</summary>
    private const string ReasonsExplained =
        "- The fifth and the sixth table say why an issue has no first commit time. \"Without a first commit time\" is the number of such issues, and each of them is counted once, in one of the columns after it.\n"
        + "- No match: no pull request of the configured repositories names the issue by its key or through a link in Jira, Jira lists none for it outside those repositories, and no commit Jira lists for it is in a commit history the store holds; "
        + "and for this issue nothing that could say otherwise was left unread: the hosts and the pull requests Jira lists were read for its row (the table under \"What was read\"), "
        + "the commits Jira lists for the issue itself are held, and where it lists one, every history that could hold it was read whole (the third and the fourth table). "
        + "Such an issue may be one that needed no code: nothing here says that a delivered issue had a pull request.\n"
        + "- No match, search not complete: nothing was found for the issue either, and that is not a finding that there is nothing: a source of its row was not read in full, or the commits Jira lists for it are not held as the issue is now, or one of them was looked for and the search was not complete.\n"
        + "- Outside scope: Jira lists for the issue a pull request outside the configured repositories, which the tool does not read, and nothing else was found for it.\n"
        + "- Candidate only: a commit Jira lists for the issue is in the commit history of a pull request, and no pull request of the configured repositories was found that names the issue by its key or through a link. A shared commit attributes nothing.\n"
        + "- Conflicting attribution: every pull request of the configured repositories that names the issue has another issue's key found for it as well, so none is attributed to it.\n"
        + "- Opened after the delivery only: every pull request attributed to the issue was opened after the issue was delivered. Such a pull request is kept and never gives the first commit time.\n"
        + "- First pull request ambiguous: of the pull requests attributed to the issue, several were opened at the same moment, the earliest of those opened by its delivery, and their commit histories do not all give the same earliest author time.\n"
        + "- History missing: the commit history of the issue's first pull request was not read, could not be read or cannot be shown to be whole. "
        + "An issue for which Jira lists a pull request of a configured repository that the store does not hold, and lists it for no other issue, is counted here too, whatever else holds of it: that pull request may be its first. One Jira lists for two issues or more is attributed to none of them, as a pull request with two keys found for it is.\n"
        + "- No usable date: the commit history of the issue's first pull request was read whole and gives no earliest author time: it lists no commit, or a commit in it has no author time.\n";

    /// <summary>The line under the fifth and the sixth table while a row with issues does not rest on sources that were all read.</summary>
    private const string ReasonsByWhatTheStoreHolds =
        "- Where a source was not read in full (the table under \"What was read\"), these are the reasons by what the store holds: with everything read an issue could be under another reason, or have a first commit time. "
        + "\"Not known\" stands where the store holds nothing for a number that rests on what was not read: that is not a count of zero.\n";

    /// <summary>The counts by route of sprint 41, with the two counts of the first table they lead to, as the owner asks for them with the <c>query</c> command.</summary>
    private const string Routes =
        "SELECT population, issue_count, key_in_branch_issue_count, key_in_title_issue_count, jira_link_issue_count, any_route_issue_count, attributed_issue_count, first_commit_issue_count "
        + "FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position;";

    private const string RoutesHead =
        "| population | issue_count | key_in_branch_issue_count | key_in_title_issue_count | jira_link_issue_count | any_route_issue_count | attributed_issue_count | first_commit_issue_count |\n"
        + "| --- | --- | --- | --- | --- | --- | --- | --- |\n";

    /// <summary>The head of the section's seventh table: by which route a pull request names an issue delivered in the sprint.</summary>
    private const string RoutesTableHead =
        "| Delivered in this sprint | Key in the source branch | Key in the title | Link in Jira | By any route |\n"
        + "| --- | ---: | ---: | ---: | ---: |\n";

    /// <summary>The head of the eighth table: the same for the issues delivered between sprints.</summary>
    private const string RoutesBetweenSprintsTableHead =
        "| Delivered between sprints, in the whole store | Key in the source branch | Key in the title | Link in Jira | By any route |\n"
        + "| --- | ---: | ---: | ---: | ---: |\n";

    /// <summary>What the section says of the seventh and the eighth table in every report.</summary>
    private const string RoutesExplained =
        "- The seventh and the eighth table count the issues that a pull request of the configured repositories names, by the route that names them: "
        + "the issue's key is in the pull request's source branch name, or in its title, or Jira lists the pull request among the issue's development links. "
        + "The routes overlap: an issue named by two of them is in both columns, and once under \"By any route\", so the three need not add up to it.\n"
        + "- An issue named by a route has an attributed pull request in the first two tables unless every pull request that names it has another issue's key found for it as well, or is one Jira lists that the store does not hold: "
        + "such an issue is under \"Conflicting attribution\" or \"History missing\" in the fifth and the sixth table. The other way round, an issue under either of those need not be named by a route: a key that two stored issues have names neither of them, by any route, and a pull request or a link with that key can still put either of them under one of the two.\n";

    /// <summary>The line under the fifth and the sixth table while the hosts and the pull request links were read for every row with issues, and the commits Jira lists are not held for an issue of one that a commit could move.</summary>
    private const string TheFirstFourReasonsByWhatTheStoreHolds =
        "- Where the commits Jira lists are not held for every issue (the table under \"What was read\"), the first four reasons are by what the store holds: "
        + "with those commits held, an issue under \"No match, search not complete\" or \"Outside scope\" could be under \"No match\" or \"Candidate only\", and one under \"Candidate only\" under another of the first four. "
        + "\"Not known\" stands under \"No match\" and \"Candidate only\" where the store holds none and such an issue could be one: that is not a count of zero.\n";

    /// <summary>An issue delivered in sprint 41 after two days in Development: its cycle does not start with a brief visit.</summary>
    private static FakeIssue AddIssueWithAnOrdinaryStart(PipelineHarness pipeline, string key) =>
        pipeline.Jira.AddIssue(key, Local(2026, 1, 6, 9)).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 7, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);

    /// <summary>An issue delivered in sprint 41 on Friday the 9th at 15:00 whose cycle starts with a brief visit, on Thursday at noon.</summary>
    private static FakeIssue AddIssueWithABriefStartInSprint41(PipelineHarness pipeline, string key) =>
        AddIssueWithABriefStart(pipeline, key, firstWorkEntry: Local(2026, 1, 8, 12), delivered: DefiningDelivery);

    /// <summary>
    /// Ten issues delivered in sprint 41, one with a first commit time and one or two for each of the eight
    /// reasons an issue has none. Those marked brief have a cycle that starts with a brief visit.
    /// <list type="bullet">
    /// <item>FAKE-1 (brief): pull request 7401, from a branch with its key, has a commit written on Monday the
    /// 5th at noon, 72 hours before the first entry into a work status.</item>
    /// <item>FAKE-2 (brief): nothing names it.</item>
    /// <item>FAKE-3: Jira lists a pull request for it in a repository that is not configured.</item>
    /// <item>FAKE-4 (brief): Jira lists for it the commit that pull request 7401 holds, and no pull request names it.</item>
    /// <item>FAKE-5 and FAKE-6 (brief): pull request 7402 has the first one's key in its branch name and the second one's in its title.</item>
    /// <item>FAKE-7: its one pull request, 7403, was opened the day after its delivery.</item>
    /// <item>FAKE-8 (brief): pull requests 7404 and 7405 were opened at the same moment, with commits written at different times.</item>
    /// <item>FAKE-9: GitHub refuses the commits of its one pull request, 7406.</item>
    /// <item>FAKE-10 (brief): the one commit of its pull request, 7407, has no author time.</item>
    /// </list>
    /// </summary>
    private static FakeGitHub AddAnIssueForEveryReason(PipelineHarness pipeline)
    {
        var github = AddDefiningIssue(pipeline);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 5, 12));

        AddIssueWithABriefStartInSprint41(pipeline, "FAKE-2");

        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-3");
        pipeline.Jira.LinkPullRequest("FAKE-3", "https://github.example.invalid/fake-org/fake-unapproved/pull/7499");

        AddIssueWithABriefStartInSprint41(pipeline, "FAKE-4");
        pipeline.Jira.LinkCommit("FAKE-4", Sha(1));

        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-5");
        AddIssueWithABriefStartInSprint41(pipeline, "FAKE-6");
        github.AddPullRequest(7402, Accounts.AuthorTwo, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-5-work").Titled("FAKE-6: one change for two issues").Commit(Sha(2), authored: Local(2026, 1, 7, 9));

        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-7");
        github.AddPullRequest(7403, Accounts.AuthorTwo, Local(2026, 1, 10, 9)).OnBranch("feature/FAKE-7-work").Commit(Sha(3), authored: Local(2026, 1, 8, 9));

        AddIssueWithABriefStartInSprint41(pipeline, "FAKE-8");
        github.AddPullRequest(7404, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-8-one-way").Commit(Sha(4), authored: Local(2026, 1, 7, 8));
        github.AddPullRequest(7405, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-8-another-way").Commit(Sha(5), authored: Local(2026, 1, 7, 9));

        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-9");
        github.AddPullRequest(7406, Accounts.AuthorTwo, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-9-work").Commit(Sha(6), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(7406), _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.NotFound));

        AddIssueWithABriefStartInSprint41(pipeline, "FAKE-10");
        github.AddPullRequest(7407, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-10-work").Commit(Sha(7), authored: null, committed: Local(2026, 1, 7, 9));
        return github;
    }

    [Test]
    public async Task Each_issue_without_a_first_commit_time_is_counted_under_the_one_reason_it_has_none_for_all_issues_and_for_the_brief_starts()
    {
        await using var pipeline = new PipelineHarness();
        AddAnIssueForEveryReason(pipeline);

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        // Nine of the ten have no first commit time, and the eight reasons hold them all: two are named in
        // the one conflict. Of the six brief starts five have none.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Reasons)).IsEqualTo(
            ReasonsHead
            + "| delivered | 10 | 9 | 1 | 0 | 1 | 1 | 2 | 1 | 1 | 1 | 1 |\n"
            + "| brief start | 6 | 5 | 1 | 0 | 0 | 1 | 1 | 0 | 1 | 0 | 1 |\n");

        // The report gives the same numbers under its own heading, for the sprint and for the issues
        // delivered between sprints, and says what each column counts.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "\n### Why an issue has no first commit time\n\n"
            + ReasonsTableHead
            + "| All issues | 9 | 1 | 0 | 1 | 1 | 2 | 1 | 1 | 1 | 1 |\n"
            + "| Cycle starts with a brief visit | 5 | 1 | 0 | 0 | 1 | 1 | 0 | 1 | 0 | 1 |\n"
            + "\n"
            + ReasonsBetweenSprintsTableHead
            + "| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + ReasonsExplained);
    }

    [Test]
    public async Task While_the_host_could_not_be_read_an_issue_nothing_was_found_for_is_never_counted_as_one_without_a_match()
    {
        // GitHub refuses its list of pull requests, so the store holds none. The defining case's issue is
        // delivered in sprint 41 and another between the sprints: nothing is found for either, and nothing
        // could have been.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.Forbidden));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        // Each issue has no first commit time in the store and is under the search that is not complete.
        // How many have no match is not known, and is never 1; nor is any other reason a count of zero.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsWithThoseBetweenSprints)).IsEqualTo(
            ReasonsWithThoseBetweenSprintsHead
            + "| 41 | delivered | 1 | 1 | NULL | 1 | NULL | NULL | NULL | NULL | NULL | NULL | NULL |\n"
            + "| 41 | brief start | 1 | 1 | NULL | 1 | NULL | NULL | NULL | NULL | NULL | NULL | NULL |\n"
            + "| NULL | delivered | 1 | 1 | NULL | 1 | NULL | NULL | NULL | NULL | NULL | NULL | NULL |\n"
            + "| NULL | brief start | 1 | 1 | NULL | 1 | NULL | NULL | NULL | NULL | NULL | NULL | NULL |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead
            + "| All issues | 1 | not known | 1 | not known | not known | not known | not known | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 1 | not known | 1 | not known | not known | not known | not known | not known | not known | not known |\n"
            + "\n"
            + ReasonsBetweenSprintsTableHead
            + "| All issues | 1 | not known | 1 | not known | not known | not known | not known | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 1 | not known | 1 | not known | not known | not known | not known | not known | not known | not known |\n"
            + "\n"
            + ReasonsExplained
            + ReasonsByWhatTheStoreHolds);
    }

    [Test]
    public async Task With_everything_read_no_line_says_that_the_reasons_are_by_what_the_store_holds()
    {
        // The defining case alone, read whole: its one issue has a first commit time.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(ReasonsTableHead + "| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n").And.DoesNotContain("by what the store holds");
    }

    [Test]
    public async Task A_row_with_no_issue_has_zero_under_every_reason_also_while_the_host_could_not_be_read_and_no_line_says_otherwise()
    {
        // Owner decision D131. The one delivered issue is of a type left out and GitHub refuses its list: no
        // row has an issue, every count is 0, and no line says that a reason is by what the store holds.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        TurnOn(pipeline, FakeJira.IssueTypeStoryId);
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.Forbidden));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Reasons)).IsEqualTo(
            ReasonsHead
            + "| delivered | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| brief start | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead
            + "| All issues but the types left out | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n").And.DoesNotContain("by what the store holds");
    }

    [Test]
    public async Task An_issue_whose_commits_are_not_held_or_were_not_looked_for_everywhere_is_not_one_without_a_match_and_the_others_still_are()
    {
        // Owner decision D142. Four issues delivered in sprint 41, and GitHub read whole. Jira lists nothing
        // for FAKE-1. For FAKE-2 it lists a commit that no pull request holds, and everything that could hold
        // it was read. For FAKE-3 it lists a commit, and what it says of it cannot be read. FAKE-4 has a pull
        // request from a branch with its key.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        foreach (var key in new[] { "FAKE-2", "FAKE-3", "FAKE-4" })
        {
            AddIssueWithAnOrdinaryStart(pipeline, key);
        }

        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-4-work").Commit(Sha(1), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(8));
        pipeline.Jira.LinkCommit("FAKE-3", Sha(9));
        RefuseTheCommitsOf(pipeline, "FAKE-3");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        // The first two were searched for everywhere and nothing was found: they have no match. Which
        // commits Jira lists for the third is not known, so it is not said to have none. How many have a
        // candidate only is not known either: it rests on the commits. What rests on the hosts and on the
        // pull request links alone is a count, zero too.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(
            ReasonsHead + "| delivered | 4 | 3 | 2 | 1 | 0 | NULL | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead + "| All issues | 3 | 2 | 1 | 0 | not known | 0 | 0 | 0 | 0 | 0 |\n").And.Contains(ReasonsExplained + TheFirstFourReasonsByWhatTheStoreHolds);

        // Reading the commits can move an issue among the first four reasons and cannot give one a first
        // commit time: the line does not say it could.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("or have a first commit time");
    }

    [Test]
    public async Task While_an_issues_commits_are_not_held_a_reason_no_issue_of_the_row_could_come_under_is_zero_and_not_unknown()
    {
        // Owner decisions D131 and D142. Three issues delivered in sprint 41, and GitHub read whole. FAKE-1
        // and FAKE-2 each have a pull request from a branch with their key, and so a first commit time;
        // what Jira says of FAKE-1's commits cannot be read. FAKE-3's one pull request was opened after
        // its delivery, and its commits are held: there are none.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-2");
        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-3");
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 7, 9));
        github.AddPullRequest(7402, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-2-work").Commit(Sha(2), authored: Local(2026, 1, 7, 9));
        github.AddPullRequest(7403, Accounts.AuthorOne, Local(2026, 1, 10, 10)).OnBranch("feature/FAKE-3-work").Commit(Sha(3), authored: Local(2026, 1, 8, 9));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));
        RefuseTheCommitsOf(pipeline, "FAKE-1");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        // The numbers of the commits are read in part for the sprint. The issue whose commits are not held
        // has a first commit time, and no commit can take that away: it can come under no reason. The one
        // issue without a time is under the reason it has by its pull request. So "No match" and "Candidate
        // only" are counts of none. In the brief-start row, of FAKE-1 alone, no issue is without a time
        // and every reason is 0.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT DISTINCT coverage, commit_link_coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41';")).IsEqualTo(
            "| coverage | commit_link_coverage |\n| --- | --- |\n| complete | partial |\n");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Reasons)).IsEqualTo(
            ReasonsHead
            + "| delivered | 3 | 1 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |\n"
            + "| brief start | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead
            + "| All issues | 1 | 0 | 0 | 0 | 0 | 0 | 1 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n");

        // No issue of the sprint is under a reason a commit could change, so no line says one could be.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("by what the store holds").And.Contains("- The commits Jira lists are not held for every issue as the issue is now: ");
    }

    [Test]
    public async Task While_only_an_issue_with_a_first_commit_time_has_commits_that_are_not_held_no_line_says_a_reason_could_be_another()
    {
        // Known before the final review, item 1. FAKE-1 has a pull request from a branch with its key, and
        // so a first commit time; what Jira says of its commits cannot be read. Jira lists for FAKE-2 a pull
        // request outside the configured repositories, and a commit, which is read and is in no history.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-2");
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(8));
        pipeline.Jira.LinkPullRequest("FAKE-2", "https://github.example.invalid/fake-org/fake-unapproved/pull/7499");
        pipeline.Jira.LinkCommit("FAKE-2", Sha(9));
        RefuseTheCommitsOf(pipeline, "FAKE-1");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        // The commits are not held for one issue of the row, and that issue has a first commit time, which
        // no commit takes away. The issue outside the repositories has its commits held: nothing can move
        // it either. So every reason is a count, and no line says that one could be another.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT commit_link_coverage, commits_could_change_reason_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered';"))
            .IsEqualTo("| commit_link_coverage | commits_could_change_reason_issue_count |\n| --- | --- |\n| partial | 0 |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(ReasonsTableHead + "| All issues | 1 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(section).DoesNotContain(TheFirstFourReasonsByWhatTheStoreHolds).And.DoesNotContain(ReasonsByWhatTheStoreHolds).And.Contains(ReasonsExplained + "\n### By which route");
    }

    [Test]
    public async Task An_issue_with_a_candidate_only_from_commits_read_before_it_changed_could_be_without_a_match_and_that_number_is_not_known()
    {
        // Known before the final review, item 2. FAKE-1 to FAKE-4 each have a pull request from a branch with
        // their key and a commit Jira lists that no history holds. Jira lists for FAKE-5 the commit of FAKE-1's
        // pull request, so FAKE-5 has a candidate only. All five then change in Jira, and the next read of the
        // commits stops at its third refusal in a row, of FAKE-2 to FAKE-4 (owner decision D145): it never
        // comes to FAKE-5. Its links are read; its commits are held as they were before it changed.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        foreach (var number in new[] { 2, 3, 4, 5 })
        {
            AddIssueWithAnOrdinaryStart(pipeline, $"FAKE-{number}");
        }

        foreach (var number in new[] { 1, 2, 3, 4 })
        {
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch($"feature/FAKE-{number}-work").Commit(Sha(number), authored: Local(2026, 1, 7, 9));
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(80 + number));
        }

        pipeline.Jira.LinkCommit("FAKE-5", Sha(1));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(ReasonsHead + "| delivered | 5 | 1 | 0 | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 |\n");

        foreach (var number in new[] { 2, 3, 4, 5 })
        {
            pipeline.Jira.Issues.Single(issue => issue.Key == $"FAKE-{number}").Reestimated(Local(2026, 1, 25, 9), 3);
        }

        foreach (var number in new[] { 2, 3, 4 })
        {
            RefuseTheCommitsOf(pipeline, $"FAKE-{number}");
        }

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        // With its commits held as it is now, FAKE-5 could have no candidate and be without a match: how many
        // are without one is not known, and the line under the tables says that a candidate only could be another reason.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT coverage, commit_link_coverage, commits_could_change_reason_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered';"))
            .IsEqualTo("| coverage | commit_link_coverage | commits_could_change_reason_issue_count |\n| --- | --- | --- |\n| complete | partial | 1 |\n");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(ReasonsHead + "| delivered | 5 | 1 | NULL | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead + "| All issues | 1 | not known | 0 | 0 | 1 | 0 | 0 | 0 | 0 | 0 |\n").And.Contains(TheFirstFourReasonsByWhatTheStoreHolds);
    }

    /// <summary>Jira refuses the commits it lists for one issue, and answers for everything else.</summary>
    private static void RefuseTheCommitsOf(PipelineHarness pipeline, string key)
    {
        var id = pipeline.Jira.IdOf(key);
        pipeline.Jira.Handler.Override(
            HttpMethod.Get,
            FakeJira.DevelopmentDetailPath,
            request => request.Query["issueId"] == id && request.Query.GetValueOrDefault("dataType", "repository") == "repository",
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
    }

    [Test]
    public async Task While_an_issue_with_a_pull_request_outside_the_repositories_has_commits_that_are_not_held_how_many_have_a_candidate_only_is_not_known()
    {
        // Jira lists for FAKE-1 a pull request outside the configured repositories and a commit, and what it
        // says of the commit cannot be read: a pull request the store holds could have that commit, which
        // would make the issue one with a candidate only. Nothing was found for no issue by a search that
        // was not complete, so the number without a match is a count: none.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssue(pipeline);
        pipeline.Jira.LinkPullRequest("FAKE-1", "https://github.example.invalid/fake-org/fake-unapproved/pull/7499");
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));
        RefuseTheCommitsOf(pipeline, "FAKE-1");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(
            ReasonsHead + "| delivered | 1 | 1 | 0 | 0 | 1 | NULL | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead + "| All issues | 1 | 0 | 0 | 1 | not known | 0 | 0 | 0 | 0 | 0 |\n").And.Contains(ReasonsExplained + TheFirstFourReasonsByWhatTheStoreHolds);
    }

    [Test]
    public async Task While_the_one_issue_nothing_was_found_for_has_commits_that_are_not_held_how_many_have_no_match_is_not_known()
    {
        // Nothing names FAKE-1, and what Jira says of the commit it lists for it cannot be read. With the
        // commit held the issue could be one without a match, or one with a candidate only: neither number
        // is a count of none.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssue(pipeline);
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));
        RefuseTheCommitsOf(pipeline, "FAKE-1");

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(
            ReasonsHead + "| delivered | 1 | 1 | NULL | 1 | 0 | NULL | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead + "| All issues | 1 | not known | 1 | 0 | not known | 0 | 0 | 0 | 0 | 0 |\n").And.Contains(ReasonsExplained + TheFirstFourReasonsByWhatTheStoreHolds);
    }

    [Test]
    public async Task Under_a_read_in_part_how_many_issues_have_no_first_commit_time_is_not_known_where_every_issue_in_the_store_has_one()
    {
        // Owner decisions D124 and D125. Pull requests are collected from Saturday 10 January, after sprint
        // 41 began. The defining case's merged pull request is collected and gives the issue a first commit
        // time; the abandoned first attempt is not collected. With everything read the issue could have
        // another first pull request, whose history gives no time.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 12, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // No issue in the store is without a first commit time, and that is not a count of none: nor is any
        // reason. The one number that is always a count is of the searches that were not complete.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(
            ReasonsHead + "| delivered | 1 | NULL | NULL | 0 | NULL | NULL | NULL | NULL | NULL | NULL | NULL |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            ReasonsTableHead + "| All issues | not known | not known | 0 | not known | not known | not known | not known | not known | not known | not known |\n").And.Contains(ReasonsExplained + ReasonsByWhatTheStoreHolds);
    }

    [Test]
    public async Task Under_a_start_date_before_the_sprint_an_issue_whose_listed_commit_was_found_nowhere_is_not_one_without_a_match()
    {
        // Owner decision D124. Pull requests are collected from 1 January, before sprint 41 began, so the
        // sprint's rows rest on a full read. Jira lists a commit for FAKE-1 that no stored history holds: a
        // pull request from before the date could hold it, so the search for it is not complete. Nothing is
        // listed for FAKE-2.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddIssueWithAnOrdinaryStart(pipeline, "FAKE-2");
        pipeline.Config["github"]!["collectFrom"] = "2026-01-01";
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 7, 10)).Commit(Sha(1), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Every source of the sprint's rows was read, so each count is a count; only the one issue is kept
        // out of "No match", and no line says a reason is by what the store holds.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, ReasonsOfAllIssues)).IsEqualTo(
            ReasonsHead + "| delivered | 2 | 2 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(ReasonsTableHead + "| All issues | 2 | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n").And.DoesNotContain("by what the store holds");
    }

    [Test]
    public async Task An_issue_is_counted_under_each_route_that_names_it_and_once_under_any_route_attributed_or_not()
    {
        // Ten issues delivered in sprint 41; FAKE-1 is the defining case's, with a brief start.
        //   FAKE-1: pull request 7401 has its key in the branch name.
        //   FAKE-2: pull request 7402 has its key in the title.
        //   FAKE-3: Jira lists pull request 7403 for it.
        //   FAKE-4: pull request 7404 has its key in the branch name and in the title, and Jira lists it.
        //   FAKE-5 and FAKE-6: pull request 7405 has the first one's key in the branch name and the second one's in the title.
        //   FAKE-7: Jira lists for it a pull request of the configured repository that the store does not hold.
        //   FAKE-8: nothing names it.
        //   FAKE-9: Jira lists for it a pull request of a repository that is not configured.
        //   FAKE-10: Jira lists for it the commit that pull request 7401 holds.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        foreach (var number in Enumerable.Range(2, 9))
        {
            AddIssueWithAnOrdinaryStart(pipeline, $"FAKE-{number}");
        }

        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 5, 12));
        github.AddPullRequest(7402, Accounts.AuthorOne, Local(2026, 1, 7, 10)).Titled("FAKE-2: a change").Commit(Sha(2), authored: Local(2026, 1, 7, 9));
        github.AddPullRequest(7403, Accounts.AuthorOne, Local(2026, 1, 7, 10)).Commit(Sha(3), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkPullRequest("FAKE-3", FakeGitHub.PullRequestWebUrl(7403));
        github.AddPullRequest(7404, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-4-work").Titled("FAKE-4: a change").Commit(Sha(4), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkPullRequest("FAKE-4", FakeGitHub.PullRequestWebUrl(7404));
        github.AddPullRequest(7405, Accounts.AuthorTwo, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-5-work").Titled("FAKE-6: one change for two issues").Commit(Sha(5), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkPullRequest("FAKE-7", FakeGitHub.PullRequestWebUrl(7499));
        pipeline.Jira.LinkPullRequest("FAKE-9", "https://github.example.invalid/fake-org/fake-unapproved/pull/7498");
        pipeline.Jira.LinkCommit("FAKE-10", Sha(1));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Three issues by each route, and seven by any: FAKE-4 is in all three columns and counted once.
        // The two a conflict names and the one whose pull request is not held are named and have no
        // attributed pull request; a pull request outside the repositories and a shared commit name nothing.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Routes)).IsEqualTo(
            RoutesHead
            + "| delivered | 10 | 3 | 3 | 3 | 7 | 4 | 4 |\n"
            + "| brief start | 1 | 1 | 0 | 0 | 1 | 1 | 1 |\n");
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(
            "\n### By which route a pull request names an issue\n\n"
            + RoutesTableHead
            + "| All issues | 3 | 3 | 3 | 7 |\n"
            + "| Cycle starts with a brief visit | 1 | 0 | 0 | 1 |\n"
            + "\n"
            + RoutesBetweenSprintsTableHead
            + "| All issues | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + RoutesExplained);

        // The three that are named and not attributed are where the note says they are. Everything was
        // read, so no line says that a number of these tables may be short.
        await Assert.That(section).Contains(ReasonsTableHead + "| All issues | 6 | 1 | 0 | 1 | 1 | 2 | 0 | 0 | 1 | 0 |\n").And.DoesNotContain("these two tables may be short");
    }

    [Test]
    public async Task Under_a_read_in_part_a_route_that_names_no_issue_in_the_store_is_not_known_and_the_report_says_a_number_may_be_short()
    {
        // Owner decisions D124 and D125. Pull requests are collected from Saturday 10 January, after sprint
        // 41 began. Of the defining case's two, the abandoned first attempt is not collected; the merged
        // one got a review on Monday the 12th and is, with the issue's key in its branch name.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 12, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The route that names the issue is a count; a route that names none in the store is not known.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, Routes)).IsEqualTo(
            RoutesHead
            + "| delivered | 1 | 1 | NULL | NULL | 1 | 1 | 1 |\n"
            + "| brief start | 1 | 1 | NULL | NULL | 1 | 1 | 1 |\n");
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            RoutesTableHead
            + "| All issues | 1 | not known | not known | 1 |\n"
            + "| Cycle starts with a brief visit | 1 | not known | not known | 1 |\n"
            + "\n"
            + RoutesBetweenSprintsTableHead
            + "| All issues | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + RoutesExplained
            + "- Where a source was not read in full (the table under \"What was read\"), a number in these two tables may be short of what the sources have, and \"not known\" stands where the store holds nothing: that is not a count of zero.\n");
    }
}
