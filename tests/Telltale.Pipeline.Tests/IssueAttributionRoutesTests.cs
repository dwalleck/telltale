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
        // The issue's key is in the pull request's description and in a commit's message, and nowhere else.
        await using var pipeline = new PipelineHarness();
        var github = AddDeliveredIssues(pipeline, 1);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Described("Synthetic description that mentions FAKE-1")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 10), message: "FAKE-1: synthetic message that mentions the key");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // A mention is not an assignment: no key is kept, the commits are not asked for, and the issue has no pull request.
        await Assert.That(await pipeline.QueryAsync<string>(Keys)).IsEmpty();
        await Assert.That(github.CommitsAskedFor).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Issues)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 0 no match in readable scope" });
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
}
