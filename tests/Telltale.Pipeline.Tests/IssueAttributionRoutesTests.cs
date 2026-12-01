using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Which pull requests are an issue's, by each route and by all of them together (first-commit start, ticket
/// 03; GLOSSARY: Issue; owner decision D119): a key in the source branch name, a key in the title, and a link
/// to the pull request among the issue's development links in Jira. The keys found by every route, taken
/// together, must be exactly one. Everything runs through the commands; the synthetic hosts are
/// <see cref="FakeGitHub"/> and <see cref="FakeJira"/>. Sprint 41 runs from Monday 5 January to Monday 19
/// January 2026.
/// </summary>
public class IssueAttributionRoutesTests
{
    /// <summary>The delivered issues of sprint 41: how many there are, have an attributed pull request and have a first commit time, and what the numbers rest on.</summary>
    private const string Coverage =
        "SELECT issue_count, attributed_issue_count, first_commit_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    /// <summary>The keys the store holds for each pull request, by where each was found.</summary>
    private const string Keys = "SELECT pr_number || ': ' || route || ' ' || issue_key FROM pull_request_issue_key ORDER BY pr_number, route, issue_key";

    /// <summary>
    /// The evidence turned on, sprint 41, a synthetic GitHub, and <paramref name="count"/> issues delivered in
    /// the sprint, FAKE-1 onwards: each in Development from Tuesday the 6th at 09:00 and done on Thursday the
    /// 8th at 09:00. No issue has a pull request: a test adds its own.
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

    /// <summary>Each delivered issue by its key: how many pull requests are attributed to it, and why it has no first commit time (empty when it has one).</summary>
    private const string Issues =
        "SELECT i.issue_key || ': ' || e.attributed_pr_count || ' ' || COALESCE(e.reason, '') FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_id";

    /// <summary>Each attributed pull request with the routes that name its issue.</summary>
    private const string Routes =
        "SELECT pr_number || ': branch ' || key_in_branch || ', title ' || key_in_title || ', jira link ' || jira_link FROM first_commit_pr ORDER BY pr_number";

    /// <summary>What the store holds of each issue's development links: whether they were read, and whether Jira lists a pull request outside the configured repositories.</summary>
    private const string LinkReads =
        "SELECT i.issue_key || ': ' || r.state || ', outside ' || r.outside_scope FROM jira_link_read r JOIN issue i ON i.issue_id = r.issue_id ORDER BY i.issue_id";

    /// <summary>The links the store holds, each as its issue and the pull request it names.</summary>
    private const string Links =
        "SELECT i.issue_key || ' -> ' || l.host || ' ' || l.repository || ' ' || l.pr_number FROM jira_pull_request_link l JOIN issue i ON i.issue_id = l.issue_id ORDER BY i.issue_id, l.pr_number";

    [Test]
    public async Task A_pull_request_whose_title_alone_holds_the_issues_key_is_the_issues_and_gives_its_first_commit_time()
    {
        // The branch holds no key: the fake's own name. The title holds the first issue's key.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Titled("FAKE-1: add the synthetic thing")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Only the key is kept, with where it was found, and the pull request's commits are asked for.
        await Assert.That((await pipeline.QueryAsync<string>(Keys)).ToArray()).IsEquivalentTo(new[] { "7401: title FAKE-1" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });
        await Assert.That((await pipeline.QueryAsync<(string, string)>("SELECT i.issue_key, e.first_commit FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id WHERE e.first_commit IS NOT NULL")).ToArray())
            .IsEquivalentTo(new[] { ("FAKE-1", "2026-01-06T16:00:00.000Z") });
    }

    [Test]
    [Arguments("FAKE-2", "FAKE-2: 0 conflicting attribution")]
    [Arguments("FAKE-999", "FAKE-2: 0 no match in readable scope")]
    public async Task A_pull_request_whose_branch_and_title_name_different_issues_is_neither_issues_also_when_only_one_key_names_a_stored_issue(string inTheTitle, string theSecondIssue)
    {
        // The branch names the first issue. The title names another: the second issue, or one the store does not hold.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work").Titled($"{inTheTitle}: add the synthetic thing")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both keys are kept, and the pull request is no issue's. An issue it names says so: that is not an issue without any pull request.
        await Assert.That((await pipeline.QueryAsync<string>(Keys)).ToArray()).IsEquivalentTo(new[] { "7401: branch FAKE-1", $"7401: title {inTheTitle}" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 conflicting attribution", theSecondIssue });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_pr")).IsEquivalentTo(new[] { 0L });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 0, 0, "complete") });
    }

    [Test]
    public async Task A_key_in_the_branch_and_the_same_key_in_the_title_are_one_pull_request_of_the_issue()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/fake-1_work").Titled("[FAKE-1] add the synthetic thing")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Two routes, one pull request: it is counted once, and its row says which routes name the issue.
        await Assert.That((await pipeline.QueryAsync<string>(Keys)).ToArray()).IsEquivalentTo(new[] { "7401: branch FAKE-1", "7401: title FAKE-1" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1 " });
        await Assert.That((await pipeline.QueryAsync<string>(Routes)).ToArray()).IsEquivalentTo(new[] { "7401: branch 1, title 1, jira link 0" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
    }

    [Test]
    [Arguments("branch", "feature/FAKE-12-work", "FAKE-12")]
    [Arguments("title", "FAKE-12: the longer number", "FAKE-12")]
    [Arguments("branch", "feature/fake-1_work", "FAKE-1")]
    [Arguments("title", "fix_FAKE-1_now", "FAKE-1")]
    [Arguments("title", "FAKE-1-follow-up (fake-1)", "FAKE-1")]
    public async Task A_whole_key_names_its_own_issue_and_never_the_issue_whose_number_it_starts_with(string route, string text, string issue)
    {
        // Twelve issues, so that FAKE-1 and FAKE-12 are both stored: a key is never the key of its first digits.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 12);
        var pullRequest = github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        _ = route == "branch" ? pullRequest.OnBranch(text) : pullRequest.Titled(text);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<string>(Keys)).ToArray()).IsEquivalentTo(new[] { $"7401: {route} {issue}" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT i.issue_key FROM first_commit_pr p JOIN issue i ON i.issue_id = p.issue_id")).ToArray()).IsEquivalentTo(new[] { issue });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (12, 1, 1, "complete") });
    }

    [Test]
    public async Task A_key_that_is_only_mentioned_in_a_description_or_a_commit_message_assigns_nothing()
    {
        // The first issue's key is in one pull request's description and in its commit's message, and nowhere
        // else. Beside it, a pull request whose title holds the second issue's key, which is an assignment.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Described("Synthetic description that mentions FAKE-1")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10), message: "FAKE-1: synthetic message that mentions the key");
        github.AddPullRequest(7402, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Titled("FAKE-2: add the synthetic thing")
            .Commit(Sha(2), authored: Local(2026, 1, 6, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // A mention is not an assignment: no key is kept for the first pull request, and the first issue has
        // no pull request. Its commits are asked for as every pull request's are (owner decision D122, as it
        // stands from ticket 06 on), and nothing is read in them but each SHA and author time.
        await Assert.That((await pipeline.QueryAsync<string>(Keys)).ToArray()).IsEquivalentTo(new[] { "7402: title FAKE-2" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401, 7402 });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 no match in readable scope", "FAKE-2: 1 " });
    }

    [Test]
    public async Task A_pull_request_that_only_the_issues_development_links_in_Jira_name_is_the_issues_and_gives_its_first_commit_time()
    {
        // Neither the branch nor the title holds a key. Jira lists the pull request for the first issue.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The link is kept as the issue and the pull request it names, and the pull request's commits are asked for (owner decision D122).
        await Assert.That(await pipeline.QueryAsync<string>(Keys)).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<(string, string, string, long)>("SELECT i.issue_key, l.host, l.repository, l.pr_number FROM jira_pull_request_link l JOIN issue i ON i.issue_id = l.issue_id")).ToArray())
            .IsEquivalentTo(new[] { ("FAKE-1", "github", FakeGitHub.Repository, 7401L) });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1 ", "FAKE-2: 0 no match in readable scope" });
        await Assert.That((await pipeline.QueryAsync<string>(Routes)).ToArray()).IsEquivalentTo(new[] { "7401: branch 0, title 0, jira link 1" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });

        // The type to ask under was taken from the issue's own summary, and only pull requests were asked for.
        await Assert.That(pipeline.Jira.DevelopmentDetailsAskedFor).IsEquivalentTo(new[] { $"{pipeline.Jira.IdOf("FAKE-1")} {FakeJira.GitHubInstanceType} pullrequest" });
    }

    [Test]
    public async Task A_pull_request_that_its_branch_its_title_and_a_link_of_Jiras_all_name_for_one_issue_is_one_pull_request_of_that_issue()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work").Titled("FAKE-1: add the synthetic thing")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Three routes agree. They are one pull request, by host, repository and number: one row, one history asked for once, one issue counted once.
        await Assert.That((await pipeline.QueryAsync<string>(Routes)).ToArray()).IsEquivalentTo(new[] { "7401: branch 1, title 1, jira link 1" });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1 " });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    [Arguments("feature/FAKE-1-work", null, "FAKE-2", "FAKE-1: 0 conflicting attribution", "FAKE-2: 0 conflicting attribution")]
    [Arguments(null, "FAKE-2: add the synthetic thing", "FAKE-1", "FAKE-1: 0 conflicting attribution", "FAKE-2: 0 conflicting attribution")]
    [Arguments(null, null, "FAKE-1,FAKE-2", "FAKE-1: 0 conflicting attribution", "FAKE-2: 0 conflicting attribution")]
    [Arguments(null, "FAKE-999: add the synthetic thing", "FAKE-1", "FAKE-1: 0 conflicting attribution", "FAKE-2: 0 no match in readable scope")]
    public async Task A_link_of_Jiras_that_names_another_issue_than_the_branch_the_title_or_another_link_leaves_the_pull_request_with_neither_issue(
        string? branch, string? title, string linkedFrom, string theFirstIssue, string theSecondIssue)
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        var pullRequest = github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        _ = branch is null ? pullRequest : pullRequest.OnBranch(branch);
        _ = title is null ? pullRequest : pullRequest.Titled(title);
        foreach (var issue in linkedFrom.Split(','))
        {
            pipeline.Jira.LinkPullRequest(issue, FakeGitHub.PullRequestWebUrl(7401));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The evidence is kept and shown as conflicting, and the pull request is assigned to no issue, also when only one of the keys names a stored issue.
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(linkedFrom.Split(',').Select(issue => $"{issue} -> github {FakeGitHub.Repository} 7401").ToArray());
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { theFirstIssue, theSecondIssue });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_pr")).IsEquivalentTo(new[] { 0L });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 0, 0, "complete") });
    }

    [Test]
    public async Task A_pull_request_the_store_does_not_hold_that_Jira_lists_for_two_issues_takes_no_first_commit_time_from_either_before_or_after_it_is_collected()
    {
        // Owner decision D149, the final review's finding 3. FAKE-1 has pull request 7401 of its own, from a
        // branch with its key. Jira lists pull request 7488 of the configured repository for FAKE-1 and for
        // FAKE-2, and the store does not hold it.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7488));
        pipeline.Jira.LinkPullRequest("FAKE-2", FakeGitHub.PullRequestWebUrl(7488));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // With two keys found for it, 7488 is neither issue's: FAKE-1 keeps its first commit time from 7401,
        // and FAKE-2, with nothing else, is under "Conflicting attribution", not "History missing".
        const string Reasons = "SELECT no_first_commit_issue_count || ' | ' || conflicting_attribution_issue_count || ' | ' || missing_history_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1 ", "FAKE-2: 0 conflicting attribution" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "1 | 1 | 0" });

        // Once 7488 is collected, without a key of its own, the same holds: both keys are found for it.
        github.AddPullRequest(7488, Accounts.AuthorTwo, Local(2026, 1, 5, 12)).Commit(Sha(2), authored: Local(2026, 1, 5, 10));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request WHERE pr_number = 7488")).ToArray()).IsEquivalentTo(new[] { 1L });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1 ", "FAKE-2: 0 conflicting attribution" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "1 | 1 | 0" });
    }

    [Test]
    public async Task A_branch_or_a_repository_that_Jira_lists_for_an_issue_is_no_link_to_a_pull_request_and_assigns_nothing()
    {
        // Jira lists a branch and a repository of the configured repository for the issue, and no pull
        // request. The repository has a pull request, on a branch and under a title without a key.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkBranch("FAKE-1", $"https://github.example.invalid/{FakeGitHub.Repository}/tree/fake-linked-branch");
        pipeline.Jira.LinkRepository("FAKE-1", $"https://github.example.invalid/{FakeGitHub.Repository}");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The issue's links were read and hold no pull request: no link to one is kept. The branch is not
        // asked for. The repository is, for the commit in it that names the issue (ticket 06): that commit
        // is in no pull request's history, so it makes no candidate either, and the issue has no match.
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0" });
        await Assert.That(pipeline.Jira.DevelopmentDetailsAskedFor).IsEquivalentTo(new[] { $"{pipeline.Jira.IdOf("FAKE-1")} {FakeJira.GitHubInstanceType} repository" });
        await Assert.That(await pipeline.QueryAsync<string>(Links)).IsEmpty();
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 no match in readable scope" });
    }

    [Test]
    [Arguments("https://github.example.invalid/fake-org/fake-unapproved/pull/7401", FakeJira.GitHubInstanceType)]
    [Arguments("https://github-elsewhere.example.invalid/fake-org/fake-sample/pull/7401", FakeJira.GitHubInstanceType)]
    [Arguments("https://tool.example.invalid/projects/fake-unapproved/pull-requests/7401", FakeJira.OtherInstanceType)]
    public async Task A_pull_request_that_Jira_lists_outside_the_configured_repositories_is_not_read_and_its_issue_says_that_it_has_one(string address, string tool)
    {
        // Jira lists for the first issue a pull request of another repository, of another server, or of
        // another tool, with the number of a pull request the configured repository has too.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", address, tool);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // That there is one is all that is kept: the first issue is not an issue without any pull request,
        // and the second, which Jira lists nothing for, is. Both sources were read, so that is not missing data.
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 1", "FAKE-2: read, outside 0" });
        await Assert.That(await pipeline.QueryAsync<string>(Links)).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 outside scope", "FAKE-2: 0 no match in readable scope" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 0, 0, "complete") });

        // Nothing was asked of GitHub but the configured repository's list, its team and the commits and
        // the reviews of its own pull request; and nothing of the address is in the store.
        await Assert.That(github.Requests.Select(request => request.Path).Distinct().Order(StringComparer.Ordinal).ToArray()).IsEquivalentTo(new[]
        {
            "/api/v3/orgs/fake-org/teams/fake-ops/members", $"/api/v3/repos/{FakeGitHub.Repository}/pulls", $"/api/v3/repos/{FakeGitHub.Repository}/pulls/7401/commits",
            $"/api/v3/repos/{FakeGitHub.Repository}/pulls/7401/reviews",
        });
        await Assert.That(pipeline.Jira.Handler.Requests.Select(request => request.Address).Distinct().Order(StringComparer.Ordinal).ToArray()).IsEquivalentTo(new[] { "https://example.invalid", "https://github.example.invalid" });
        var bytes = await pipeline.ReadDatabaseBytesAsync();
        await Assert.That(new[] { "fake-unapproved", "github-elsewhere", "tool.example" }.Where(text => bytes.Contains(text, StringComparison.OrdinalIgnoreCase))).IsEmpty();
    }

    [Test]
    [Arguments("the branch was deleted")]
    [Arguments("the fork it came from was deleted")]
    public async Task A_pull_request_whose_source_branch_is_gone_is_still_its_issues_by_what_its_own_record_says(string how)
    {
        // The first pull request's branch holds the first issue's key and is gone: it was deleted after the
        // pull request was closed, or the fork it was in was deleted. The branch's name is still in the pull
        // request's record. The second is linked from Jira, and its branch is gone the same way.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        var byBranch = github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Closed(Local(2026, 1, 7, 12));
        var byLink = github.AddPullRequest(7402, Accounts.AuthorOne, Local(2026, 1, 6, 12))
            .Commit(Sha(2), authored: Local(2026, 1, 6, 10)).Merged(Local(2026, 1, 7, 12));
        foreach (var pullRequest in new[] { byBranch, byLink })
        {
            _ = how == "the branch was deleted" ? pullRequest.SourceBranchDeleted() : pullRequest.FromADeletedFork();
        }

        pipeline.Jira.LinkPullRequest("FAKE-2", FakeGitHub.PullRequestWebUrl(7402));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // A pull request is one by host, repository and number: the match is of its record, and nothing asks whether the branch is still there.
        await Assert.That((await pipeline.QueryAsync<string>(Routes)).ToArray()).IsEquivalentTo(new[] { "7401: branch 1, title 0, jira link 0", "7402: branch 0, title 0, jira link 1" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });
        await Assert.That(github.Requests.Select(request => request.Path).Distinct().Order(StringComparer.Ordinal).ToArray()).IsEquivalentTo(new[]
        {
            "/api/v3/orgs/fake-org/teams/fake-ops/members",
            $"/api/v3/repos/{FakeGitHub.Repository}/pulls",
            FakeGitHub.CommitsPath(7401), $"/api/v3/repos/{FakeGitHub.Repository}/pulls/7401/reviews",
            FakeGitHub.CommitsPath(7402), $"/api/v3/repos/{FakeGitHub.Repository}/pulls/7402/reviews",
        });
    }

    [Test]
    public async Task Nothing_a_title_or_a_link_holds_besides_the_key_and_the_pull_request_it_names_is_written_anywhere_and_no_key_or_number_is_shown()
    {
        // One issue named by a title and by a link, another by a link alone and by a link outside the configured repositories.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Titled("FAKE-1: add the synthetic thing").Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(7402, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        pipeline.Jira.LinkPullRequest("FAKE-2", FakeGitHub.PullRequestWebUrl(7402));
        pipeline.Jira.LinkPullRequest("FAKE-2", "https://github.example.invalid/fake-org/fake-unapproved/pull/88");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var ran = pipeline.Out.ToString().Replace(pipeline.Directory, "", StringComparison.Ordinal);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);

        // The scan reads what the evidence is in: the store holds the keys and the links, and the report the section.
        var files = await pipeline.ReadAllFilesAsync();
        var report = files[Path.Combine("reports", "sprint-41.md")];
        await Assert.That((await pipeline.QueryAsync<string>(Routes)).ToArray()).IsEquivalentTo(new[] { "7401: branch 0, title 1, jira link 1", "7402: branch 0, title 0, jira link 1" });
        await Assert.That(files["store.db"]).Contains("FAKE-1");
        await Assert.That(report).Contains(Heading);

        // What may be stored and never shown: the issues' keys, the pull requests' numbers, the commits. An
        // issue's ID is in none of the four either on a run in which no request failed; a message about a
        // request for an issue's links that failed names it (the test after this one).
        string[] notShown = ["FAKE-", "7401", "7402", pipeline.Jira.IdOf("FAKE-1"), pipeline.Jira.IdOf("FAKE-2"), .. github.Shas];
        var shown = new[] { (Where: "the report", Text: report), (Where: "query", Text: queried), (Where: "standard output", Text: ran), (Where: "standard error", Text: pipeline.Error.ToString()) };
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();

        // What may not be written anywhere, the store included: a title, a branch name, an address, the people
        // Jira names with a linked pull request, and anything of a repository that is not configured.
        string[] forbidden = [.. github.ForbiddenText, .. pipeline.Jira.ForbiddenText, "fake-unapproved", "/pull/"];
        await Assert.That(forbidden).Contains("FAKE-1: add the synthetic thing").And.Contains(FakeDevelopmentLink.AuthorName).And.Contains(FakeDevelopmentLink.ReviewerName)
            .And.Contains(FakeGitHub.PullRequestWebUrl(7401)).And.Contains(pipeline.Jira.DevelopmentLinks[0].Title).And.Contains(pipeline.Jira.DevelopmentLinks[0].BranchName);
        var written = files.Select(file => (Where: file.Key, Text: file.Value)).Concat(shown);
        await Assert.That((from place in written from text in forbidden where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
    }

    [Test]
    public async Task A_message_about_an_issues_links_that_could_not_be_read_names_the_issues_ID_and_nothing_else_of_the_issue_or_its_pull_requests()
    {
        // Two issues, each named by a title and by a link. Jira refuses the links of the second, and answers
        // with words that name a person.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 2);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Titled("FAKE-1: add the synthetic thing").Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(7402, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).Titled("FAKE-2: add another synthetic thing").Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        pipeline.Jira.LinkPullRequest("FAKE-2", FakeGitHub.PullRequestWebUrl(7402));
        var second = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == second,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal naming Fake Person One"],"errors":{}}""", System.Net.HttpStatusCode.Forbidden));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var ran = pipeline.Out.ToString().Replace(pipeline.Directory, "", StringComparison.Ordinal);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);
        var said = pipeline.Error.ToString().ReplaceLineEndings("\n");

        // The message names the request, and with it Jira's internal ID of the issue: digits, as derive's
        // lines on changelog anomalies give them. That is the one thing of the issue it holds.
        await Assert.That(said).IsEqualTo(
            $"Jira: the development links of issue {second} could not be read (Jira answered 403 (Forbidden) to GET rest/dev-status/latest/issue/summary?issueId={second}.). "
            + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n");

        // Neither stream, the report nor what query prints holds a key, a pull request's number, a commit,
        // a title, a branch name, an address or a person. The ID is on standard error alone.
        var files = await pipeline.ReadAllFilesAsync();
        var shown = new[] { (Where: "the report", Text: files[Path.Combine("reports", "sprint-41.md")]), (Where: "query", Text: queried), (Where: "standard output", Text: ran), (Where: "standard error", Text: said) };
        string[] notShown = ["FAKE-", "7401", "7402", "/pull/", "Fake Person", .. github.Shas, .. github.ForbiddenText, .. pipeline.Jira.ForbiddenText];
        await Assert.That(notShown).Contains("FAKE-2: add another synthetic thing").And.Contains(FakeGitHub.PullRequestWebUrl(7402)).And.Contains(FakeDevelopmentLink.AuthorName);
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
        await Assert.That(shown.Where(place => place.Text.Contains(second, StringComparison.Ordinal)).Select(place => place.Where)).IsEquivalentTo(new[] { "standard error" });
    }
}
