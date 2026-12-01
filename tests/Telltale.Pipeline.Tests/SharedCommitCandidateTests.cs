using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// What a shared commit establishes (first-commit start, ticket 06; GLOSSARY: Issue; the spec's "Shared
/// SHA"): a commit Jira lists among an issue's development links is looked for, by its SHA, in the commit
/// history of every collected pull request, whatever its branch name and its title. A pull request that holds
/// it is a candidate and no more. Everything runs through the commands; the synthetic hosts are
/// <see cref="FakeJira"/>, <see cref="FakeGitHub"/> and <see cref="FakeAdo"/>. Sprint 41 runs from Monday 5
/// January to Monday 19 January 2026.
/// </summary>
public class SharedCommitCandidateTests
{
    /// <summary>The commits the store holds as listed by Jira, each as its issue and the SHA.</summary>
    private const string CommitLinks = "SELECT i.issue_key || ' -> ' || l.sha FROM jira_commit_link l JOIN issue i ON i.issue_id = l.issue_id ORDER BY i.issue_id, l.sha";

    /// <summary>Each candidate: the issue, the pull request that holds a commit Jira lists for it, and whether that pull request is the issue's by a key or a link as well.</summary>
    private const string Candidates =
        "SELECT i.issue_key || ': ' || c.host || ' ' || c.pr_number || ', attributed ' || c.attributed FROM first_commit_candidate c JOIN issue i ON i.issue_id = c.issue_id ORDER BY i.issue_id, c.host, c.pr_number";

    /// <summary>Each delivered issue: its attributed pull requests, its first commit time, why it has none, the commits Jira lists for it, the pull requests that hold one, and what the search came to.</summary>
    private const string Issues =
        """
        SELECT i.issue_key || ': ' || e.attributed_pr_count || ' attributed, first commit ' || COALESCE(e.first_commit, 'none') || ', ' || COALESCE(e.reason, 'no reason')
               || '; ' || e.linked_commit_count || ' linked, ' || e.candidate_pr_count || ' candidates, ' || COALESCE(e.candidate_lookup, 'no lookup')
        FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_id
        """;

    /// <summary>The view's counts of what the search came to, for the delivered issues of sprint 41.</summary>
    private const string Outcomes =
        """
        SELECT issue_count, single_candidate_issue_count, multiple_candidates_issue_count, no_candidate_issue_count, candidate_lookup_incomplete_issue_count,
               candidate_corroborates_issue_count, coverage
        FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'
        """;

    /// <summary>What the two kinds of numbers of sprint 41's delivered issues rest on: the first two tables' (the hosts and Jira's pull request links), and the commits Jira lists.</summary>
    private const string Coverages =
        "SELECT 'evidence ' || coverage || ', commits ' || commit_link_coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    /// <summary>The sources of the evidence as the last derive saw them, in their order.</summary>
    private const string Sources = "SELECT source || ': ' || state FROM first_commit_source ORDER BY position";

    /// <summary>What the store holds of each issue's two reads: its pull request links, and its commits.</summary>
    private const string Reads =
        """
        SELECT i.issue_key || ': pull requests ' || COALESCE((SELECT r.state FROM jira_link_read r WHERE r.issue_id = i.issue_id), 'never asked')
               || ', commits ' || COALESCE((SELECT c.state FROM jira_commit_read c WHERE c.issue_id = i.issue_id), 'never asked')
        FROM issue i ORDER BY i.issue_id
        """;

    /// <summary>The line under the third and the fourth table while the commits Jira lists are not held, as the issue is now, for an issue of the third table and for none of the fourth.</summary>
    private const string CommitsNotAllRead =
        "- The commits Jira lists are not held for every issue as the issue is now: what Jira says of an issue's commits could not be read, or was not asked for since the issue was fetched or last changed. "
        + "So a number in the third table may be short of what Jira has, and \"not known\" stands in it where the store holds nothing: that is not a count of zero. "
        + "The first two tables do not rest on those commits.\n";

    private static string StoredWithoutCommits(string issueId, string because) =>
        $"Jira: the commits among the development links of issue {issueId} could not be read ({because}). It is stored without them, so no commit of it is looked for in the commit histories; they are asked for again at the next sync.\n";

    private static string StoredWithoutPullRequests(string issueId, string because) =>
        $"Jira: the pull requests among the development links of issue {issueId} could not be read ({because}). It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n";

    /// <summary>The line under the third and the fourth table while some issue's commit was found by a search that was not of everything.</summary>
    private const string MoreMayHoldIt =
        "- For some of the issues counted under one pull request or under several, the search was not of everything, for one of the reasons just given: more pull requests may hold such a commit than were found.\n";

    /// <summary>The head of the section's third table: what became of the commits Jira lists for the issues delivered in the sprint.</summary>
    private const string CandidatesTableHead =
        "| Commits Jira lists for the issues delivered in this sprint | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |\n"
        + "| --- | ---: | ---: | ---: | ---: | ---: |\n";

    /// <summary>
    /// The evidence turned on, sprint 41, a synthetic GitHub, and <paramref name="count"/> issues delivered in
    /// the sprint, FAKE-1 onwards: each in Development from Tuesday the 6th at 09:00 and done on Thursday the
    /// 8th at 09:00. No issue has a pull request or a linked commit: a test adds its own.
    /// </summary>
    private static FakeGitHub AddDeliveredIssues(PipelineHarness pipeline, int count)
    {
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in Enumerable.Range(1, count))
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        }

        return github;
    }

    [Test]
    public async Task A_commit_Jira_lists_for_an_issue_that_one_pull_request_holds_makes_it_a_candidate_and_gives_the_issue_no_first_commit_time()
    {
        // The pull request has no key in its branch name or its title, and Jira does not list it. Its second
        // commit is one Jira lists for the first issue. The second issue has nothing.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12))
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10))
            .Commit(Sha(2), authored: Local(2026, 1, 6, 11))
            .Merged(Local(2026, 1, 7, 12));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(2));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The commit is kept as the issue's ID and the SHA, and the history of a pull request that nothing
        // names an issue for is read all the same: that is where the commit is looked for.
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1 -> {Sha(2)}" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });

        // The pull request is a candidate for the issue and is not the issue's: no pull request is attributed
        // to it, and it has no first commit time, though the candidate's history has author times.
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: github 7401, attributed 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 0 attributed, first commit none, candidate only; 1 linked, 1 candidates, single candidate",
            "FAKE-2: 0 attributed, first commit none, no match in readable scope; 0 linked, 0 candidates, no lookup",
        });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_pr")).IsEquivalentTo(new[] { 0L });

        // The view and the report give how many issues the search came to what for, and nothing of any one issue.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (2, 1, 0, 0, 0, 0, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(CandidatesTableHead + "| All issues | 1 | 0 | 0 | 0 | 0 |\n");

        // Everything that could hold the commit was read whole, so the one pull request found is the one
        // that holds it: the store says so of the issue, and no line says that more may.
        await Assert.That((await pipeline.QueryAsync<(long, long?)>(
            "SELECT (SELECT candidate_search_whole FROM first_commit_issue WHERE candidate_lookup IS NOT NULL), (SELECT more_candidates_possible_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered')")).ToArray())
            .IsEquivalentTo(new (long, long?)[] { (1, 0) });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("more pull requests may hold");
    }

    [Test]
    public async Task One_commit_in_pull_requests_of_two_hosts_and_in_a_release_that_gathers_several_makes_several_candidates_and_none_is_the_issues()
    {
        // Three issues, both hosts, no key anywhere. The first issue's commit is in a pull request on GitHub,
        // in one on Azure DevOps (a repository keeps its SHAs when it is moved) and in a release on GitHub
        // that gathers the commits of all three. The second issue's commit is in its own pull request and in
        // the release. The third issue's commit is in the release alone.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 3);
        var ado = FakeAdo.For(pipeline);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Closed(Local(2026, 1, 6, 15));
        ado.AddPullRequest(51, AdoIdentities.AuthorOne, Local(2026, 1, 5, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Abandoned(Local(2026, 1, 6, 16));
        github.AddPullRequest(7402, Accounts.AuthorTwo, Local(2026, 1, 6, 13)).Commit(Sha(2), authored: Local(2026, 1, 6, 11)).Merged(Local(2026, 1, 7, 9));
        github.AddPullRequest(7409, Accounts.AuthorThree, Local(2026, 1, 7, 12))
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Commit(Sha(2), authored: Local(2026, 1, 6, 11)).Commit(Sha(3), authored: Local(2026, 1, 6, 12))
            .Merged(Local(2026, 1, 7, 15));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(2));
        pipeline.Jira.LinkCommit("FAKE-3", Sha(3));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Every pull request that holds the commit is a candidate, on either host and whatever became of it:
        // the abandoned one and the one closed without a merge too. None is chosen, by its state or otherwise.
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: ado 51, attributed 0", "FAKE-1: github 7401, attributed 0", "FAKE-1: github 7409, attributed 0",
            "FAKE-2: github 7402, attributed 0", "FAKE-2: github 7409, attributed 0",
            "FAKE-3: github 7409, attributed 0",
        });

        // No issue has a pull request or a first commit time: not the two with several candidates, and not
        // the one whose only candidate is the release.
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 0 attributed, first commit none, candidate only; 1 linked, 3 candidates, multiple candidates",
            "FAKE-2: 0 attributed, first commit none, candidate only; 1 linked, 2 candidates, multiple candidates",
            "FAKE-3: 0 attributed, first commit none, candidate only; 1 linked, 1 candidates, single candidate",
        });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_pr")).IsEquivalentTo(new[] { 0L });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (3, 1, 2, 0, 0, 0, "complete") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 3 | 0 | 0 | 0 | 0 | 0 | 0 |\n").And.Contains(CandidatesTableHead + "| All issues | 1 | 2 | 0 | 0 | 0 |\n");
    }

    [Test]
    public async Task A_commit_that_no_pull_request_holds_is_a_search_that_found_none_only_because_everything_was_read_and_an_issue_without_a_commit_is_in_no_count()
    {
        // Jira lists a commit for the first issue that is in no pull request. It lists nothing for the
        // second. The one pull request was read whole and holds another commit.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The commits are asked for of the one issue that has some, under the tool the summary names for them.
        await Assert.That(pipeline.Jira.DevelopmentDetailsAskedFor).IsEquivalentTo(new[] { $"{pipeline.Jira.IdOf("FAKE-1")} {FakeJira.GitHubInstanceType} repository" });
        await Assert.That(await pipeline.QueryAsync<string>(Candidates)).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 0 attributed, first commit none, no match in readable scope; 1 linked, 0 candidates, no candidate",
            "FAKE-2: 0 attributed, first commit none, no match in readable scope; 0 linked, 0 candidates, no lookup",
        });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (2, 0, 0, 1, 0, 0, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(CandidatesTableHead + "| All issues | 0 | 0 | 1 | 0 | 0 |\n");
    }

    [Test]
    [Arguments("its commits are refused", "failed")]
    [Arguments("its list of commits is as long as GitHub's lists get", "truncated")]
    public async Task While_a_pull_requests_history_is_not_whole_a_commit_found_nowhere_is_a_search_that_is_not_complete_and_one_found_elsewhere_is_found(string why, string state)
    {
        // Two issues, each with a commit Jira lists. The second issue's is in pull request 7402, read whole.
        // The first issue's is in no history the store holds; pull request 7401's history is not whole.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        var notWhole = github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(7402, Accounts.AuthorTwo, Local(2026, 1, 6, 13)).Commit(Sha(2), authored: Local(2026, 1, 6, 11));
        if (why == "its commits are refused")
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(7401), _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", System.Net.HttpStatusCode.NotFound));
        }
        else
        {
            foreach (var index in Enumerable.Range(0, FakeGitHub.MostCommitsListed))
            {
                notWhole.Commit(Sha(1000 + index), authored: Local(2026, 1, 6, 11));
            }
        }

        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(2));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The history that is not whole may hold the first issue's commit: that none was found is not said
        // to be none. The second issue's commit was found, which no unread history can undo.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || commits FROM pull_request ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { $"7401: {state}", "7402: read" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 0 attributed, first commit none, no match in readable scope; 1 linked, 0 candidates, incomplete",
            "FAKE-2: 0 attributed, first commit none, candidate only; 1 linked, 1 candidates, single candidate",
        });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (2, 1, 0, 0, 1, 0, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(CandidatesTableHead + "| All issues | 1 | 0 | 0 | 1 | 0 |\n");
    }

    [Test]
    public async Task A_commit_found_in_one_pull_request_while_another_history_is_not_whole_is_found_in_one_and_nothing_says_that_no_other_holds_it()
    {
        // The review's case (finding 3). Pull request 7401 holds the commit Jira lists for the first issue
        // and was read whole. A release, 7409, has as many commits as GitHub's lists get, so its history
        // cannot be shown to be whole: whether it holds the commit too cannot be known. The second issue's
        // commit is in 7402 and in 7403, and the same holds of it.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(7402, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(7403, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        var release = github.AddPullRequest(7409, Accounts.AuthorThree, Local(2026, 1, 7, 12));
        foreach (var index in Enumerable.Range(0, FakeGitHub.MostCommitsListed))
        {
            release.Commit(Sha(1000 + index), authored: Local(2026, 1, 6, 11));
        }

        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(2));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // What was found stays found: one pull request for the first issue, two for the second. The store
        // says of each that its search was not of everything, the view counts both, and the section says
        // that more pull requests may hold such a commit, and nowhere that exactly one does.
        await Assert.That((await pipeline.QueryAsync<string>(
            "SELECT i.issue_key || ': ' || e.candidate_lookup || ', search whole ' || e.candidate_search_whole FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_id")).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: single candidate, search whole 0", "FAKE-2: multiple candidates, search whole 0" });
        await Assert.That((await pipeline.QueryAsync<(long?, long?, long?, long?, string)>(
            "SELECT single_candidate_issue_count, multiple_candidates_issue_count, candidate_lookup_incomplete_issue_count, more_candidates_possible_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'")).ToArray())
            .IsEquivalentTo(new (long?, long?, long?, long?, string)[] { (1, 1, 0, 2, "complete") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(CandidatesTableHead + "| All issues | 1 | 1 | 0 | 0 | 0 |\n").And.Contains("That is not a search that found none. " + "An issue whose commits Jira lists are held, as the issue is now, and for which Jira lists none is in none of the four.");
        await Assert.That(section).Contains(MoreMayHoldIt + "- A pull request that holds such a commit is a candidate");
        await Assert.That(new[] { "exactly one", "only one", "only pull request" }.Where(claim => section.Contains(claim, StringComparison.OrdinalIgnoreCase))).IsEmpty();
    }

    [Test]
    [Arguments("the host's pull requests are collected from a start date after the sprint began")]
    [Arguments("the host could not be read")]
    public async Task While_a_hosts_pull_requests_are_not_all_in_the_store_a_commit_found_nowhere_is_a_search_that_is_not_complete(string why)
    {
        // Jira lists a commit for the issue that is in no history the store holds, and every history the
        // store holds is whole. The store does not hold every pull request of the host.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));
        if (why == "the host could not be read")
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", System.Net.HttpStatusCode.NotFound));
        }
        else
        {
            github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 12, 12)).Commit(Sha(1), authored: Local(2026, 1, 12, 10));
            pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        }

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // A host that cannot be read fails the command after everything else was read, derived and reported.
        await Assert.That(exit).IsEqualTo(why == "the host could not be read" ? 1 : 0);

        // Of the histories the store holds none has the commit, and all are whole. The store does not hold
        // every pull request of the host, so the search is not complete: a count of searches that found
        // none is not known, and never 1.
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 attributed, first commit none, no match in readable scope; 1 linked, 0 candidates, incomplete" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (1, null, null, null, 1, null, "partial") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(CandidatesTableHead + "| All issues | not known | not known | not known | 1 | not known |\n");
    }

    [Test]
    public async Task Under_a_start_date_a_commit_found_nowhere_is_never_a_search_that_found_none_though_the_sprint_began_after_the_date()
    {
        // The review's case (finding 1). GitHub's pull requests are collected from 3 January, and sprint 41
        // began on the 5th, so the sprint's own pull requests are all in the store (owner decision D124).
        // Pull request 7401 was merged on 2 January and holds the commit Jira lists for the issue: it was
        // last active before the start date and is never collected. Pull request 7402 is, and is read whole.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-03";
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 1, 12)).Commit(Sha(1), authored: Local(2026, 1, 1, 10)).Merged(Local(2026, 1, 2, 9));
        github.AddPullRequest(7402, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The sprint's rows rest on everything the first two tables need. The search for the commit does
        // not: a pull request of any age can hold it, and those from before the start date are not in the
        // store. So it is a search that is not complete, whichever sprint the issue was delivered in.
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM pull_request")).ToArray()).IsEquivalentTo(new[] { 7402L });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits complete" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 attributed, first commit none, no match in readable scope; 1 linked, 0 candidates, incomplete" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (1, 0, 0, 0, 1, 0, "complete") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(CandidatesTableHead + "| All issues | 0 | 0 | 0 | 1 | 0 |\n");
        await Assert.That(section).Contains("or a host's pull requests are collected from a start date (collectFrom), whenever the issue was delivered: a pull request of any age can hold the commit");
    }

    /// <summary>An answer of Jira's about an issue's commits that the tool cannot take for them, with the request it answers and what the tool says of it.</summary>
    private static (string Path, Func<StubRequest, HttpResponseMessage> Answer, string Said) Unreadable(string how, string detailRequest) => how switch
    {
        "a refusal of the commits" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal naming Fake Person One"],"errors":{}}""", System.Net.HttpStatusCode.Forbidden),
            $"Jira answered 403 (Forbidden) to {detailRequest}."),
        "a commit whose ID is the short one" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errors":[],"detail":[{"repositories":[{"name":"Synthetic name","url":"https://github.example.invalid/fake-org/fake-sample","commits":[{"id":"5ad0009","displayId":"5ad0009"}]}]}]}"""),
            "Jira's development detail answered in a shape this tool does not understand (FormatException)."),
        "a commit whose ID is not hexadecimal" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errors":[],"detail":[{"repositories":[{"name":"Synthetic name","commits":[{"id":"Synthetic text, forty characters long ok"}]}]}]}"""),
            "Jira's development detail answered in a shape this tool does not understand (FormatException)."),
        "a commit without an ID" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errors":[],"detail":[{"repositories":[{"name":"Synthetic name","commits":[{"displayId":"5ad0009","message":"Synthetic message naming Fake Person One"}]}]}]}"""),
            "Jira's development detail answered in a shape this tool does not understand (KeyNotFoundException)."),
        "no commit where the summary counted one" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errors":[],"detail":[]}"""),
            "Jira's development detail answered in a shape this tool does not understand (FormatException)."),
        "errors of its own beside the commits" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json($$"""{"errors":[{"message":"Synthetic error naming Fake Person One"}],"detail":[{"repositories":[{"commits":[{"id":"{{Sha(9)}}"}]}]}]}"""),
            "Jira's development detail answered in a shape this tool does not understand (FormatException)."),
        "a summary without the kind commits are listed under" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json($$"""{"errors":[],"configErrors":[],"summary":{"pullrequest":{"overall":{"count":1},"byInstanceType":{"{{FakeJira.GitHubInstanceType}}":{"count":1,"name":"Fake GitHub"} } } } }"""),
            "Jira's development summary answered in a shape this tool does not understand (KeyNotFoundException)."),
        "commits counted and no tool named" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json($$"""{"errors":[],"configErrors":[],"summary":{"pullrequest":{"overall":{"count":1},"byInstanceType":{"{{FakeJira.GitHubInstanceType}}":{"count":1,"name":"Fake GitHub"} } },"repository":{"overall":{"count":1},"byInstanceType":{} } } }"""),
            "Jira's development summary answered in a shape this tool does not understand (FormatException)."),
        _ => throw new ArgumentOutOfRangeException(nameof(how)),
    };

    [Test]
    [Arguments("a refusal of the commits")]
    [Arguments("a commit whose ID is the short one")]
    [Arguments("a commit whose ID is not hexadecimal")]
    [Arguments("a commit without an ID")]
    [Arguments("no commit where the summary counted one")]
    [Arguments("errors of its own beside the commits")]
    [Arguments("a summary without the kind commits are listed under")]
    [Arguments("commits counted and no tool named")]
    public async Task An_issue_whose_commits_Jira_does_not_give_keeps_its_pull_request_links_and_has_a_lookup_that_is_not_complete_which_is_not_a_search_that_found_none(string how)
    {
        // Owner decision D142. Three issues. Jira lists a pull request and a commit for the first, and what
        // it says of the commit cannot be read. It lists nothing for the second, and says so readably. For
        // the third it lists a commit that no pull request holds.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 3);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(9));
        pipeline.Jira.LinkCommit("FAKE-3", Sha(8));
        var first = pipeline.Jira.IdOf("FAKE-1");
        var (path, answer, said) = Unreadable(how, $"GET rest/dev-status/latest/issue/detail?issueId={first}&applicationType={FakeJira.GitHubInstanceType}&dataType=repository");
        pipeline.Jira.Handler.Override(HttpMethod.Get, path, request => request.Query["issueId"] == first && request.Query.GetValueOrDefault("dataType", "repository") == "repository", answer);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The read of the first issue's commits failed, and that is all that failed: the pull request Jira
        // lists for it is stored, and the read of its pull request links is a read. The message names the
        // kind of failure and nothing from the answer.
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(StoredWithoutCommits(first, said));
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits failed", "FAKE-2: pull requests read, commits read", "FAKE-3: pull requests read, commits read" });
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-3 -> {Sha(8)}" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM jira_pull_request_link")).ToArray()).IsEquivalentTo(new[] { 7401L });

        // The first issue has its pull request and its first commit time, as it would without any commit.
        // Which commits Jira lists for it is not known, so its lookup is not complete. The second issue's
        // commits were read and there are none: nothing was to be looked for, which is another thing. The
        // third issue's search found none and was of everything: that its own commits and every history
        // were read is what it rests on, and another issue's commits are not among those.
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 1 attributed, first commit 2026-01-06T16:00:00.000Z, no reason; 0 linked, 0 candidates, incomplete",
            "FAKE-2: 0 attributed, first commit none, no match in readable scope; 0 linked, 0 candidates, no lookup",
            "FAKE-3: 0 attributed, first commit none, no match in readable scope; 1 linked, 0 candidates, no candidate",
        });

        // The first two tables rest on the hosts and on the pull request links, which were all read: no
        // number in them is "not known", and no line says that Jira's links were not read. The numbers of
        // the commits are marked on their own.
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: partial" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits partial" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (3, null, null, 1, 1, null, "complete") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 3 | 1 | 1 | 1 | 0 | 0 | 0 |\n").And.DoesNotContain("were not all read");
        await Assert.That(section).Contains(CandidatesTableHead + "| All issues | not known | not known | 1 | 1 | not known |\n").And.Contains(CommitsNotAllRead + "- The third and the fourth table are of");
    }

    /// <summary>
    /// The evidence turned on, sprint 41, a synthetic GitHub, and <paramref name="count"/> issues delivered in
    /// the sprint, each with one pull request, numbered 7400 and the issue's number, on a branch and under a
    /// title without any key and with one commit. Jira lists the pull request for the issue, and the commit.
    /// </summary>
    private static FakeGitHub AddIssuesEachWithALinkedPullRequestAndItsCommit(PipelineHarness pipeline, int count)
    {
        var github = AddDeliveredIssues(pipeline, count);
        foreach (var number in Enumerable.Range(1, count))
        {
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(number));
        }

        return github;
    }

    /// <summary>The detail requests of the kind made since <paramref name="before"/> requests had been made, as the keys of their issues in the order asked.</summary>
    private static string DetailsAskedSince(PipelineHarness pipeline, int before, string kind) =>
        string.Join(' ', pipeline.Jira.DevelopmentDetailsAskedFor.Skip(before).Where(asked => asked.EndsWith(" " + kind, StringComparison.Ordinal))
            .Select(asked => pipeline.Jira.Issues.Single(issue => issue.Id == asked.Split(' ')[0]).Key));

    [Test]
    public async Task While_every_answer_about_commits_is_in_another_shape_the_pull_request_links_attribute_at_every_sync_and_every_sync_fails_for_the_commits_alone()
    {
        // Owner decisions D141 and D142. Four issues, each with a pull request and a commit Jira lists. Every
        // answer for commits comes in a shape the tool does not know: the commits are under another name.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequestAndItsCommit(pipeline, 4);
        var otherShape = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => otherShape && request.Query["dataType"] == "repository",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"repositories":[{"name":"Synthetic name","commitList":[{"sha":"Synthetic text naming Fake Person One"}]}]}]}"""));
        const string Said = "Jira's development detail answered in a shape this tool does not understand (KeyNotFoundException).";
        const string AttributedAndNotLookedUp = "1 attributed, first commit 2026-01-06T16:00:00.000Z, no reason; 0 linked, 0 candidates, incomplete";

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The third issue in a row whose commits cannot be read ends the asking for commits in this read, and
        // the command fails for that. The pull request links of all four issues are read all the same.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutCommits(pipeline.Jira.IdOf("FAKE-1"), Said) + StoredWithoutCommits(pipeline.Jira.IdOf("FAKE-2"), Said)
            + $"{Said} Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose linked commits could not be read, so no more of them were asked for in this read. "
            + "The linked commits of 0 of 4 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of the commits Jira lists ends without failing, a report says that their last read failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: pull requests read, commits failed", "FAKE-2: pull requests read, commits failed", "FAKE-3: pull requests read, commits failed", "FAKE-4: pull requests read, commits never asked",
        });
        await Assert.That(DetailsAskedSince(pipeline, 0, "pullrequest")).IsEqualTo("FAKE-1 FAKE-2 FAKE-3 FAKE-4");
        await Assert.That(DetailsAskedSince(pipeline, 0, "repository")).IsEqualTo("FAKE-1 FAKE-2 FAKE-3");

        foreach (var sync in new[] { 1, 2, 3 })
        {
            // Every issue has its pull request and its first commit time by Jira's link, at every sync. No
            // commit of any is known, so no lookup is complete; that is said of the commits alone, and
            // nothing says that Jira's links to pull requests were not read.
            await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(Enumerable.Range(1, 4).Select(number => $"FAKE-{number}: {AttributedAndNotLookedUp}"));
            await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: failed read" });
            await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits partial" });
            var section = SectionOf(await pipeline.ReadReportAsync(41));
            await Assert.That(section).Contains("| All issues | 4 | 4 | 4 | 4 | 0 | 0 | 0 |\n").And.DoesNotContain("were not all read");
            await Assert.That(section).Contains(CandidatesTableHead + "| All issues | not known | not known | not known | 4 | not known |\n").And.Contains(CommitsNotAllRead);

            // How current the commits are is not said of commits that were not read.
            await Assert.That(section).DoesNotContain("The commits Jira lists are as of each issue's last change");
            if (sync == 3)
            {
                break;
            }

            // The next sync asks for the commits of all four and for no pull request links, which it holds.
            // Jira gives the commits of none: the read of them failed, and the command says so and fails.
            var asked = pipeline.Jira.DevelopmentDetailsAskedFor.Count;
            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
                StoredWithoutCommits(pipeline.Jira.IdOf("FAKE-4"), Said) + StoredWithoutCommits(pipeline.Jira.IdOf("FAKE-1"), Said)
                + StoredWithoutCommits(pipeline.Jira.IdOf("FAKE-2"), Said) + StoredWithoutCommits(pipeline.Jira.IdOf("FAKE-3"), Said)
                + "Jira was asked for the linked commits of 4 issues and gave none of them, so the read of them failed. Each is stored without them and is asked about again at the next sync. "
                + "Until a read of the commits Jira lists ends without failing, a report says that their last read failed.\n");
            await Assert.That(DetailsAskedSince(pipeline, asked, "pullrequest")).IsEqualTo("");
            await Assert.That(DetailsAskedSince(pipeline, asked, "repository")).IsEqualTo("FAKE-4 FAKE-1 FAKE-2 FAKE-3");
        }

        // Jira answers in the known shape. The next run reads the commits of all four and nothing else, and
        // each is found in the pull request that is the issue's by its link.
        otherShape = false;
        pipeline.Error.GetStringBuilder().Clear();
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: read" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (4, 4, 0, 0, 0, 4, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("The commits Jira lists are not held")
            .And.Contains("- The commits Jira lists are as of each issue's last change in Jira, as its links to pull requests are:");
    }

    [Test]
    public async Task While_every_answer_about_pull_requests_cannot_be_read_the_commits_make_candidates_at_every_sync_and_every_sync_fails_for_the_pull_request_links_alone()
    {
        // Owner decision D142, the other way round. Four issues, each with a pull request and a commit Jira
        // lists. Every answer for pull requests gives one without its address.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequestAndItsCommit(pipeline, 4);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["dataType"] == "pullrequest",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"pullRequests":[{"id":"#7402","name":"Synthetic title naming Fake Person One"}]}]}"""));
        const string Said = "Jira's development detail answered in a shape this tool does not understand (KeyNotFoundException).";
        const string CandidateOnly = "0 attributed, first commit none, candidate only; 1 linked, 1 candidates, single candidate";

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The third issue in a row whose pull request links cannot be read ends the asking for them in this
        // read, and the command fails for that. The commits of all four issues are read all the same.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutPullRequests(pipeline.Jira.IdOf("FAKE-1"), Said) + StoredWithoutPullRequests(pipeline.Jira.IdOf("FAKE-2"), Said)
            + $"{Said} Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose linked pull requests could not be read, so no more of them were asked for in this read. "
            + "The linked pull requests of 0 of 4 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of the pull requests Jira lists ends without failing, a report says that their last read failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: pull requests failed, commits read", "FAKE-2: pull requests failed, commits read", "FAKE-3: pull requests failed, commits read", "FAKE-4: pull requests never asked, commits read",
        });

        foreach (var sync in new[] { 1, 2, 3 })
        {
            // Every issue has its candidate at every sync, and no pull request: that its links to pull
            // requests were not read is said, and nothing says that the commits were not.
            await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(Enumerable.Range(1, 4).Select(number => $"FAKE-{number}: {CandidateOnly}"));
            await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: failed read", "jira commit links: read" });
            await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence partial, commits complete" });
            var section = SectionOf(await pipeline.ReadReportAsync(41));
            await Assert.That(section).Contains("| All issues | 4 | not known | not known | not known | not known | not known | not known |\n").And.Contains("- The sources of this evidence were not all read for this sprint");
            await Assert.That(section).Contains(CandidatesTableHead + "| All issues | 4 | not known | not known | not known | not known |\n").And.DoesNotContain("The commits Jira lists are not held");
            if (sync == 3)
            {
                break;
            }

            // The next sync asks for the pull request links of all four and for no commits, which it holds.
            var asked = pipeline.Jira.DevelopmentDetailsAskedFor.Count;
            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
                StoredWithoutPullRequests(pipeline.Jira.IdOf("FAKE-4"), Said) + StoredWithoutPullRequests(pipeline.Jira.IdOf("FAKE-1"), Said)
                + StoredWithoutPullRequests(pipeline.Jira.IdOf("FAKE-2"), Said) + StoredWithoutPullRequests(pipeline.Jira.IdOf("FAKE-3"), Said)
                + "Jira was asked for the linked pull requests of 4 issues and gave none of them, so the read of them failed. Each is stored without them and is asked about again at the next sync. "
                + "Until a read of the pull requests Jira lists ends without failing, a report says that their last read failed.\n");
            await Assert.That(DetailsAskedSince(pipeline, asked, "repository")).IsEqualTo("");
            await Assert.That(DetailsAskedSince(pipeline, asked, "pullrequest")).IsEqualTo("FAKE-4 FAKE-1 FAKE-2 FAKE-3");
        }
    }

    [Test]
    public async Task A_request_for_commits_that_Jira_does_not_take_stops_the_read_and_keeps_the_pull_request_links_read_of_that_issue_before_it()
    {
        // Two issues, each with a pull request and a commit Jira lists. Jira answers the request for the
        // first issue's commits with 401: that is the client giving up, never one issue's failure.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequestAndItsCommit(pipeline, 2);
        var first = pipeline.Jira.IdOf("FAKE-1");
        var refused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => refused && request.Query["issueId"] == first && request.Query["dataType"] == "repository",
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message naming Fake Person One"],"errors":{}}""", System.Net.HttpStatusCode.Unauthorized));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The read stops at once, for both kinds: the second issue is asked about nothing. The first issue's
        // pull request links were read before the stop and are kept; its commits are stored as not read.
        // The message says of each kind how far it came.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira answered 401 (Unauthorized) to GET rest/dev-status/latest/issue/detail?issueId={first}&applicationType={FakeJira.GitHubInstanceType}&dataType=repository. "
            + "The linked pull requests of 1 of 2 issues and the linked commits of 0 of 2 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of the pull requests Jira lists ends without failing, a report says that their last read failed. "
            + "Until a read of the commits Jira lists ends without failing, a report says that their last read failed. "
            + $"The read stopped at issue {first}: it is stored without its linked commits. It is asked about again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits failed", "FAKE-2: pull requests never asked, commits never asked" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM jira_pull_request_link")).ToArray()).IsEquivalentTo(new[] { 7401L });
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: failed read", "jira commit links: failed read" });

        // Jira takes the request again. The next run asks the second issue for both, which was never asked,
        // and then the first for its commits alone.
        refused = false;
        var asked = pipeline.Jira.DevelopmentDetailsAskedFor.Count;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(DetailsAskedSince(pipeline, asked, "pullrequest")).IsEqualTo("FAKE-2");
        await Assert.That(DetailsAskedSince(pipeline, asked, "repository")).IsEqualTo("FAKE-2 FAKE-1");
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: read" });
    }

    [Test]
    public async Task A_request_for_the_last_issues_commits_that_Jira_does_not_take_fails_the_read_of_the_commits_alone_since_every_pull_request_link_was_read()
    {
        // Owner decisions D142 and D145. Two issues, each with a pull request and a commit Jira lists. Jira
        // answers the request for the second issue's commits with 401, and the second issue is the last
        // one: by then the pull request links of both were read, so nothing of that kind was left to ask.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequestAndItsCommit(pipeline, 2);
        var second = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["issueId"] == second && request.Query["dataType"] == "repository",
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message naming Fake Person One"],"errors":{}}""", System.Net.HttpStatusCode.Unauthorized));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The client gave up, so the command fails. It fails for the commits: the read of the pull request
        // links came to its end with every issue answered, and nothing is said of it.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira answered 401 (Unauthorized) to GET rest/dev-status/latest/issue/detail?issueId={second}&applicationType={FakeJira.GitHubInstanceType}&dataType=repository. "
            + "The linked commits of 1 of 2 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of the commits Jira lists ends without failing, a report says that their last read failed. "
            + $"The read stopped at issue {second}: it is stored without its linked commits. It is asked about again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests read, commits failed" });
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: failed read" });

        // Both pull requests are their issues', and the first two tables rest on a full read.
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits partial" });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| All issues | 2 | 2 | 2 | 2 | 0 | 0 | 0 |\n").And.DoesNotContain("were not all read");
    }

    [Test]
    public async Task One_issue_whose_commits_and_another_whose_pull_requests_Jira_does_not_give_each_lose_that_alone_and_each_is_asked_again_for_that_alone()
    {
        // Owner decision D142. Three issues, each with a pull request and a commit Jira lists. Jira refuses
        // the commits of the first and the pull requests of the second.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequestAndItsCommit(pipeline, 3);
        var (first, second) = (pipeline.Jira.IdOf("FAKE-1"), pipeline.Jira.IdOf("FAKE-2"));
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath,
            request => (request.Query["issueId"] == first && request.Query["dataType"] == "repository") || (request.Query["issueId"] == second && request.Query["dataType"] == "pullrequest"),
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal naming Fake Person One"],"errors":{}}""", System.Net.HttpStatusCode.Forbidden));
        string Refused(string id, string kind) => $"Jira answered 403 (Forbidden) to GET rest/dev-status/latest/issue/detail?issueId={id}&applicationType={FakeJira.GitHubInstanceType}&dataType={kind}.";

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // One issue of each is not the endpoint failing: the command succeeds and says what each issue is stored without.
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(StoredWithoutCommits(first, Refused(first, "repository")) + StoredWithoutPullRequests(second, Refused(second, "pullrequest")));
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits failed", "FAKE-2: pull requests failed, commits read", "FAKE-3: pull requests read, commits read" });

        // The first keeps its pull request and loses its candidates; the second keeps its candidate and has
        // no pull request; the third has both, and its commit agrees with its link.
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 1 attributed, first commit 2026-01-06T16:00:00.000Z, no reason; 0 linked, 0 candidates, incomplete",
            "FAKE-2: 0 attributed, first commit none, candidate only; 1 linked, 1 candidates, single candidate",
            "FAKE-3: 1 attributed, first commit 2026-01-06T16:00:00.000Z, no reason; 1 linked, 1 candidates, single candidate",
        });
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: partial", "jira commit links: partial" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence partial, commits partial" });

        // The next sync asks each of the two for what it lacks, and for nothing it holds.
        var asked = pipeline.Jira.DevelopmentDetailsAskedFor.Count;
        await pipeline.RunAllAsync(["sync"]);

        await Assert.That(DetailsAskedSince(pipeline, asked, "repository")).IsEqualTo("FAKE-1");
        await Assert.That(DetailsAskedSince(pipeline, asked, "pullrequest")).IsEqualTo("FAKE-2");
    }

    [Test]
    public async Task A_commit_in_a_pull_request_that_is_the_issues_by_its_key_agrees_with_the_key_and_the_pull_request_is_still_one()
    {
        // The pull request's branch holds the issue's key, and its history holds a commit Jira lists for the issue.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Commit(Sha(2), authored: Local(2026, 1, 6, 11));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(2));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Two commits of one pull request are one candidate, and it is the issue's own: the shared commits
        // agree with the key. The issue still has one pull request, and its first commit time from it.
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: github 7401, attributed 1" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: 1 attributed, first commit 2026-01-06T16:00:00.000Z, no reason; 2 linked, 1 candidates, single candidate" });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT pr_number, selected FROM first_commit_pr")).ToArray()).IsEquivalentTo(new[] { (7401L, 1L) });
        await Assert.That((await pipeline.QueryAsync<(long?, long?)>("SELECT attributed_issue_count, first_commit_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'")).ToArray())
            .IsEquivalentTo(new (long?, long?)[] { (1, 1) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (1, 1, 0, 0, 0, 1, "complete") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n").And.Contains(CandidatesTableHead + "| All issues | 1 | 0 | 0 | 0 | 1 |\n");
    }

    [Test]
    public async Task A_candidate_opened_before_the_issues_own_pull_request_neither_takes_its_place_nor_gives_the_time_and_takes_no_pull_request_from_another_issue()
    {
        // The first issue's own pull request, 7402, has its key in the branch and was opened on Wednesday.
        // Jira lists for the issue a commit written on Monday. It is in 7401, which names no issue and was
        // opened on Tuesday, before 7402; and in 7403, which is the second issue's by its branch.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 8)).Commit(Sha(5), authored: Local(2026, 1, 5, 12)).Merged(Local(2026, 1, 6, 9));
        github.AddPullRequest(7402, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-1-work").Commit(Sha(2), authored: Local(2026, 1, 7, 9));
        github.AddPullRequest(7403, Accounts.AuthorTwo, Local(2026, 1, 7, 11)).OnBranch("feature/FAKE-2-work").Commit(Sha(5), authored: Local(2026, 1, 5, 12)).Commit(Sha(3), authored: Local(2026, 1, 7, 10));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(5));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both pull requests that hold the commit are candidates for the first issue and neither is its
        // pull request: 7402 alone is, it is the one selected, and the first commit time is its Wednesday
        // commit, not the Monday one of the candidate opened earlier.
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: github 7401, attributed 0", "FAKE-1: github 7403, attributed 0" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT i.issue_key || ': ' || p.pr_number || ', selected ' || p.selected FROM first_commit_pr p JOIN issue i ON i.issue_id = p.issue_id ORDER BY p.pr_number")).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: 7402, selected 1", "FAKE-2: 7403, selected 1" });

        // The second issue keeps the pull request its branch names, with the earliest author time of its
        // whole history, though that pull request is a candidate for another issue.
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: 1 attributed, first commit 2026-01-07T15:00:00.000Z, no reason; 1 linked, 2 candidates, multiple candidates",
            "FAKE-2: 1 attributed, first commit 2026-01-05T18:00:00.000Z, no reason; 0 linked, 0 candidates, no lookup",
        });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (2, 0, 1, 0, 0, 0, "complete") });
    }

    [Test]
    public async Task The_counts_are_given_for_the_issues_whose_cycle_starts_with_a_brief_visit_and_for_those_delivered_between_sprints_as_the_first_two_tables_are()
    {
        // The defining case: FAKE-1, delivered in sprint 41 after a brief first visit, with two pull requests
        // of its own. Jira lists for it a commit of the first. FAKE-2 is delivered between the sprints, also
        // after a brief first visit; Jira lists for it the commit of the pull request that is FAKE-1's.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        pipeline.Jira.LinkCommit("FAKE-1", Sha(3));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(4));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1: github {FirstAttempt}, attributed 1", $"FAKE-2: github {Merged}, attributed 0" });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            CandidatesTableHead
            + "| All issues | 1 | 0 | 0 | 0 | 1 |\n"
            + "| Cycle starts with a brief visit | 1 | 0 | 0 | 0 | 1 |\n"
            + "\n"
            + "| Commits Jira lists for the issues delivered between sprints, in the whole store | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |\n"
            + "| --- | ---: | ---: | ---: | ---: | ---: |\n"
            + "| All issues | 1 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + "- The third and the fourth table are of the commits Jira lists among an issue's development links.");

        // The same rows are what the owner reads through query, as numbers of issues.
        var queried = await HarnessSteps.QueryAsync(pipeline,
            "SELECT sprint_id, population, single_candidate_issue_count, multiple_candidates_issue_count, no_candidate_issue_count, candidate_lookup_incomplete_issue_count, candidate_corroborates_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' OR sprint_id IS NULL ORDER BY sprint_id IS NULL, population_position;");
        await Assert.That(queried).Contains("| 41 | delivered | 1 | 0 | 0 | 0 | 1 |").And.Contains("| 41 | brief start | 1 | 0 | 0 | 0 | 1 |");
    }

    [Test]
    public async Task An_issue_of_a_type_left_out_of_the_evidence_has_no_candidate_and_is_in_no_count()
    {
        // Two issues delivered in sprint 41, each with a commit Jira lists that pull request 7401 holds. The second is of the type left out.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline, FakeIssueType.Spike.Id);
        pipeline.Config["briefVisitThresholds"] = new System.Text.Json.Nodes.JsonObject { [Workflow.Development.Id] = 5 };
        var github = FakeGitHub.For(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-1", Local(2026, 1, 8, 12), Local(2026, 1, 9, 15));
        AddIssueOfAnExcludedType(pipeline, "FAKE-2", Local(2026, 1, 8, 12), Local(2026, 1, 9, 15));
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(1));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both commits are stored, since collecting does not look at an issue's type. Only the first issue is looked up.
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1 -> {Sha(1)}", $"FAKE-2 -> {Sha(1)}" });
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: github 7401, attributed 0" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, long?, long?, string)>(Outcomes)).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, long?, long?, string)[] { (1, 1, 0, 0, 0, 0, "complete") });
    }

    [Test]
    public async Task A_commit_listed_twice_is_one_commit_and_an_issues_commits_are_what_Jira_lists_for_it_at_its_last_read()
    {
        // Jira lists one commit for the issue under two connected tools and in two repositories, and a second commit once.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1).ToUpperInvariant());
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1), "https://tool.example.invalid/projects/fake-moved");
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1), "https://tool.example.invalid/projects/fake-moved", FakeJira.OtherInstanceType);
        pipeline.Jira.LinkCommit("FAKE-1", Sha(8), "https://tool.example.invalid/projects/fake-moved", FakeJira.OtherInstanceType);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Each tool the summary names for commits is asked once. A SHA is kept once, in lower case, and
        // nothing of the repository it was listed in: the pull request that holds it is found by the SHA alone.
        var first = pipeline.Jira.IdOf("FAKE-1");
        await Assert.That(pipeline.Jira.DevelopmentDetailsAskedFor).IsEquivalentTo(new[] { $"{first} {FakeJira.GitHubInstanceType} repository", $"{first} {FakeJira.OtherInstanceType} repository" });
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1 -> {Sha(1)}", $"FAKE-1 -> {Sha(8)}" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 attributed, first commit none, candidate only; 2 linked, 1 candidates, single candidate" });
        await Assert.That(await pipeline.ReadDatabaseBytesAsync()).DoesNotContain("fake-moved");

        // Jira lists nothing for the issue any more, and the issue changed: its links are read again (owner
        // decision D137), and what the store held of them goes with that read. A sync that finds the issue
        // as stored asks for nothing.
        pipeline.Jira.Unlink("FAKE-1");
        pipeline.Jira.Issues.Single().Reestimated(Local(2026, 1, 20, 9), 5);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var asked = pipeline.Jira.Handler.Requests.Count(request => request.Path.Contains("dev-status", StringComparison.Ordinal));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.Handler.Requests.Count(request => request.Path.Contains("dev-status", StringComparison.Ordinal))).IsEqualTo(asked);
        await Assert.That(await pipeline.QueryAsync<string>(CommitLinks)).IsEmpty();
        await Assert.That(await pipeline.QueryAsync<string>(Candidates)).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 attributed, first commit none, no match in readable scope; 0 linked, 0 candidates, no lookup" });
    }

    [Test]
    public async Task A_SHA_of_sixty_four_digits_is_a_whole_one_and_is_kept_and_looked_for_like_one_of_forty()
    {
        // The review's finding 5. A repository that names its commits by SHA-256 has SHAs of 64 hexadecimal
        // digits. Jira lists one for the issue, and a pull request holds it.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        var sha256 = Sha(1) + "00000000000000000000000a";
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(sha256, authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkCommit("FAKE-1", sha256);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(sha256.Length).IsEqualTo(64);
        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1 -> {sha256}" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 attributed, first commit none, candidate only; 1 linked, 1 candidates, single candidate" });
    }

    [Test]
    public async Task A_search_that_found_none_for_an_issue_delivered_between_sprints_is_counted_in_the_fourth_table()
    {
        // The review's finding 6. The defining case's issue is delivered in sprint 41 and has no commit Jira
        // lists. FAKE-2 is delivered between the sprints; Jira lists a commit for it that no pull request
        // holds, and everything that could hold it was read whole: no host has a start date.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddSprint42();
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-2");
        pipeline.Jira.LinkCommit("FAKE-2", Sha(9));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, long?, long?)>(
            "SELECT population, no_candidate_issue_count, candidate_lookup_incomplete_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id IS NULL ORDER BY population_position")).ToArray())
            .IsEquivalentTo(new (string, long?, long?)[] { ("delivered", 1, 0), ("brief start", 1, 0) });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            CandidatesTableHead
            + "| All issues | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 |\n"
            + "\n"
            + "| Commits Jira lists for the issues delivered between sprints, in the whole store | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |\n"
            + "| --- | ---: | ---: | ---: | ---: | ---: |\n"
            + "| All issues | 0 | 0 | 1 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 1 | 0 | 0 |\n");
    }

    [Test]
    public async Task The_commits_of_an_issue_that_is_no_longer_in_the_store_go_with_it()
    {
        await using var pipeline = new PipelineHarness();
        AddDeliveredIssues(pipeline, 2);
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(2));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1 -> {Sha(1)}", $"FAKE-2 -> {Sha(2)}" });

        // The second issue is deleted in Jira. A backfill removes it from the store, and the commits Jira
        // listed for it and the read of them with it. It asks about the commits of the issue that is left
        // again, as a backfill asks for everything (owner decision D137).
        pipeline.Jira.Delete(pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-2"));
        var asked = pipeline.Jira.DevelopmentDetailsAskedFor.Count;
        await pipeline.RunAllAsync(["backfill"]);

        await Assert.That((await pipeline.QueryAsync<string>("SELECT sha FROM jira_commit_link")).ToArray()).IsEquivalentTo(new[] { Sha(1) });
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read" });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM jira_commit_read")).IsEquivalentTo(new[] { 1L });
        await Assert.That(DetailsAskedSince(pipeline, asked, "repository")).IsEqualTo("FAKE-1");
    }

    [Test]
    public async Task A_read_under_a_changed_list_of_repositories_that_stops_keeps_no_commit_of_an_issue_it_did_not_come_to()
    {
        // Three issues, each with a commit Jira lists, read under the one configured repository.
        await using var pipeline = new PipelineHarness();
        AddDeliveredIssues(pipeline, 3);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM jira_commit_link")).IsEquivalentTo(new[] { 3L });

        // A repository is added, so every issue is asked about again. Jira does not take the request for the second.
        pipeline.Config["github"]!["repositories"] = new System.Text.Json.Nodes.JsonArray(FakeGitHub.Repository, "fake-org/fake-second");
        pipeline.Jira.Handler.On(HttpMethod.Get, "/api/v3/repos/fake-org/fake-second/pulls", StubHttpHandler.Json("[]"));
        var second = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == second,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", System.Net.HttpStatusCode.Unauthorized));

        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);

        // Everything read of the links before goes with the list it was read under, the commits too: an
        // issue the read did not come to has no row that says its links were read, and no commit that a
        // derive would still look up as if they had been.
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(new[] { $"FAKE-1 -> {Sha(1)}" });
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests failed, commits failed", "FAKE-3: pull requests never asked, commits never asked",
        });
    }

    [Test]
    public async Task No_SHA_pull_request_number_or_issue_key_is_in_the_report_in_what_query_prints_or_on_the_console_and_nothing_else_of_a_linked_commit_is_written_anywhere()
    {
        // Every outcome at once: a commit in one pull request, one in several on two hosts, one in none,
        // and one in a pull request of the issue's own.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 4);
        var ado = FakeAdo.For(pipeline);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        ado.AddPullRequest(51, AdoIdentities.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(7404, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-4-work").Commit(Sha(4), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(1));
        pipeline.Jira.LinkCommit("FAKE-2", Sha(2));
        pipeline.Jira.LinkCommit("FAKE-3", Sha(9));
        pipeline.Jira.LinkCommit("FAKE-4", Sha(4));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var ran = pipeline.Out.ToString().Replace(pipeline.Directory, "", StringComparison.Ordinal);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);
        var files = await pipeline.ReadAllFilesAsync();
        var report = files[Path.Combine("reports", "sprint-41.md")];

        // The scan reads what the outcomes are in: the store holds the SHAs, and the report's table the four outcomes.
        await Assert.That(files["store.db"]).Contains(Sha(9)).And.Contains(Sha(1));
        await Assert.That(report).Contains(CandidatesTableHead + "| All issues | 2 | 1 | 1 | 0 | 1 |\n");
        await Assert.That(queried).Contains("single_candidate_issue_count");

        // What may be stored and never shown: a SHA, whole or as Jira shortens it, a pull request's number,
        // an issue's key and its ID.
        string[] notShown =
        [
            "FAKE-", "7401", "7404", "5ad0", .. github.Shas, .. ado.Shas, Sha(9),
            .. Enumerable.Range(1, 4).Select(number => pipeline.Jira.IdOf($"FAKE-{number}")),
        ];
        var shown = new[] { (Where: "the report", Text: report), (Where: "query", Text: queried), (Where: "standard output", Text: ran), (Where: "standard error", Text: pipeline.Error.ToString()) };
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();

        // What may not be written anywhere, the store included: who wrote a linked commit, its message, the
        // file it changed, and the address of the repository Jira lists it in.
        string[] forbidden = [.. github.ForbiddenText, .. ado.ForbiddenText, .. pipeline.Jira.ForbiddenText, "/commit/", "/blob/"];
        await Assert.That(forbidden).Contains(FakeDevelopmentLink.CommitMessage).And.Contains(FakeDevelopmentLink.CommitFilePath).And.Contains(FakeDevelopmentLink.AuthorName).And.Contains(FakeGitHub.RepositoryWebUrl);
        var written = files.Select(file => (Where: file.Key, Text: file.Value)).Concat(shown);
        await Assert.That((from place in written from text in forbidden where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
    }
}
