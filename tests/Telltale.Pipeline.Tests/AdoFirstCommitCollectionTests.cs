using System.Net;
using Telltale.Core.Secrets;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Collecting the first-commit evidence from Azure DevOps (first-commit start, ticket 05; owner decisions
/// D119, D120, D122, D126 and D127): where a key is looked for, that every pull request has its commits asked
/// for and when, what is kept of a commit, when a history is not whole, and what a commit history that
/// cannot be read does to the read and to the issue. The reads follow the rules the threads have. The
/// synthetic host is <see cref="FakeAdo"/>, and no test here has a GitHub token; sprint 41 runs from Monday
/// 5 January to Monday 19 January 2026.
/// </summary>
public class AdoFirstCommitCollectionTests
{
    private const string Commits = "SELECT pr_number || ': ' || commits FROM pull_request WHERE host = 'ado' ORDER BY pr_number";
    private const string Histories = "SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request WHERE host = 'ado' ORDER BY pr_number";
    private const string HostState = "SELECT state || ', keys ' || issue_keys_read FROM pull_request_host WHERE host = 'ado'";

    /// <summary>The delivered issues of sprint 41: how many there are, have an attributed pull request and have a first commit time, and what the numbers rest on.</summary>
    private const string Coverage =
        "SELECT issue_count, attributed_issue_count, first_commit_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    /// <summary>Why each issue without a first commit time has none, by the number its fixture gave it.</summary>
    private const string Reasons = "SELECT p.pr_number || ': ' || e.reason FROM first_commit_issue e JOIN first_commit_pr p ON p.issue_id = e.issue_id WHERE e.reason IS NOT NULL ORDER BY p.pr_number";

    /// <summary>
    /// The evidence turned on, sprint 41, Azure DevOps alone, and <paramref name="count"/> issues delivered in
    /// the sprint, each with one pull request numbered as the issue: opened on Tuesday the 6th at noon from a
    /// branch that holds the issue's key, with one commit written that morning at 10:00, approved on
    /// Wednesday and completed on Wednesday at noon.
    /// </summary>
    private static FakeAdo AddIssuesEachWithACompletedPullRequest(PipelineHarness pipeline, int count)
    {
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        pipeline.Secrets.Remove(SecretName.GitHubToken);
        var ado = FakeAdo.For(pipeline);
        foreach (var number in Enumerable.Range(1, count))
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            ado.AddPullRequest(number, AdoIdentities.AuthorOne, Local(2026, 1, 6, 12)).OnBranch($"feature/FAKE-{number}-work")
                .Commit(Sha(number), authored: Local(2026, 1, 6, 10))
                .Voted(AdoIdentities.Reviewer, 10, Local(2026, 1, 7, 10))
                .Completed(Local(2026, 1, 7, 12));
        }

        return ado;
    }

    private static Func<StubRequest, HttpResponseMessage> Answer(string how) => how switch
    {
        "a refusal" => StubHttpHandler.Json("""{"message":"Synthetic refusal naming Fake Ado Author One"}""", HttpStatusCode.NotFound),
        "an unknown shape" => StubHttpHandler.Json("""{"commits":"Synthetic text of another shape naming Fake Ado Author One"}"""),
        "a SHA that is none" => StubHttpHandler.Json("""{"count":1,"value":[{"commitId":"Synthetic text naming Fake Ado Author One","author":{"date":"2026-01-06T16:00:00Z"}}]}"""),
        _ => throw new ArgumentOutOfRangeException(nameof(how)),
    };

    private static string CommitsCall(int number) => $"GET Fake%20Project/_apis/git/repositories/fake-ado-sample/pullRequests/{number}/commits?$top=100&api-version=7.1";

    private static string ThreadsCall(int number) => $"GET Fake%20Project/_apis/git/repositories/fake-ado-sample/pullRequests/{number}/threads?api-version=7.1";

    private static string MessageOf(string how, int number) => how switch
    {
        "a refusal" => $"Azure DevOps answered 404 (NotFound) to {CommitsCall(number)}.",
        "an unknown shape" => "Azure DevOps's pull request commits answered in a shape this tool does not understand (KeyNotFoundException).",
        _ => "Azure DevOps's pull request commits answered in a shape this tool does not understand (FormatException).",
    };

    /// <summary>Gives <paramref name="pullRequest"/> <paramref name="more"/> commits beside the one it has, each written on Tuesday at 11:00.</summary>
    private static void AddCommits(FakeAdoPullRequest pullRequest, int more)
    {
        foreach (var index in Enumerable.Range(0, more))
        {
            pullRequest.Commit(Sha((pullRequest.Number * 1000) + index), authored: Local(2026, 1, 6, 11));
        }
    }

    [Test]
    public async Task A_key_is_looked_for_in_the_branch_name_and_in_the_title_and_every_pull_request_has_its_commits_asked_for_with_or_without_a_key()
    {
        // Two issues, each with the pull request of its number. Six more pull requests, each with a commit.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        FakeAdoPullRequest Add(int number) => ado.AddPullRequest(number, AdoIdentities.AuthorTwo, Local(2026, 1, 6, 13)).Commit(Sha(number), authored: Local(2026, 1, 6, 11)).Completed(Local(2026, 1, 7, 12));

        // No key anywhere; text of a key's shape that names no configured project.
        Add(3);
        Add(4).OnBranch("other-1/utf-8-fix").Titled("Synthetic ISO-8601 title");

        // The first issue's key: in the branch alone, typed in lower case with an underscore after it; in the
        // title alone; in both, which is one key found twice.
        Add(5).OnBranch("bugfix/fake-1_cleanup");
        Add(6).Titled("FAKE-1: synthetic tidying");
        Add(7).OnBranch("feature/FAKE-1-again").Titled("Synthetic work for FAKE-1");

        // The branch names the first issue and the title the second: the two disagree.
        Add(8).OnBranch("feature/FAKE-1-or").Titled("FAKE-2 synthetic");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Each key is kept as Jira spells it, with where it was found, and nothing else of a branch name or a title is.
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, route, issue_key FROM pull_request_issue_key WHERE host = 'ado' ORDER BY pr_number, route")).ToArray()).IsEquivalentTo(new[]
        {
            (1L, "branch", "FAKE-1"), (2L, "branch", "FAKE-2"), (5L, "branch", "FAKE-1"), (6L, "title", "FAKE-1"),
            (7L, "branch", "FAKE-1"), (7L, "title", "FAKE-1"), (8L, "branch", "FAKE-1"), (8L, "title", "FAKE-2"),
        });

        // The commits are asked for of every pull request, also of the two that have no key (owner decision
        // D122, as it stands from ticket 06 on): a commit Jira lists for an issue is looked for in every history.
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 6, 7, 8 });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: read", "4: read", "5: read", "6: read", "7: read", "8: read" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT DISTINCT pr_number FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { 1L, 2L, 3L, 4L, 5L, 6L, 7L, 8L });

        // The pull request whose branch and title disagree is neither issue's (owner decision D119); the others with a key are the first issue's.
        await Assert.That((await pipeline.QueryAsync<(string, long)>("SELECT i.issue_key, p.pr_number FROM first_commit_pr p JOIN issue i ON i.issue_id = p.issue_id ORDER BY p.pr_number")).ToArray())
            .IsEquivalentTo(new[] { ("FAKE-1", 1L), ("FAKE-2", 2L), ("FAKE-1", 5L), ("FAKE-1", 6L), ("FAKE-1", 7L) });
    }

    [Test]
    [Arguments("no title", "branch")]
    [Arguments("a null title", "branch")]
    [Arguments("no source branch", "title")]
    public async Task A_list_entry_without_its_title_or_its_source_branch_gives_no_key_by_it_and_is_read_like_any_other(string given, string routeLeft)
    {
        // No saved page of the vendor says that every entry of the list has both members, and without the
        // evidence neither is read. This entry lacks one of them; the other holds the issue's key.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 1);
        var members = given switch
        {
            "no title" => """ "sourceRefName":"refs/heads/feature/FAKE-1-work" """,
            "a null title" => """ "sourceRefName":"refs/heads/feature/FAKE-1-work","title":null """,
            _ => """ "title":"FAKE-1: synthetic work" """,
        };
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ListPath, request => request.Query.GetValueOrDefault("$skip", "0") == "0", StubHttpHandler.Json(
            $$"""{"count":1,"value":[{"pullRequestId":1,"status":"completed","creationDate":"2026-01-06T18:00:00.0000000Z","closedDate":"2026-01-07T18:00:00.0000000Z",{{members}}}]}"""));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The read ends, the pull request is stored with its threads, and the member that is there gives its key.
        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read" });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_event WHERE pr_number = 1")).IsEquivalentTo(new[] { 1L });
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, route, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (1L, routeLeft, "FAKE-1") });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    public async Task A_later_sync_asks_again_for_the_commits_of_an_open_pull_request_and_of_one_closed_since_and_never_for_those_of_one_read_after_it_closed()
    {
        // Four issues. The first pull request is completed and the second abandoned; the third and the fourth are open.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 4);
        ado.PullRequests[1].Abandoned(Local(2026, 1, 7, 12));
        var (closing, open) = (ado.PullRequests[2].Reactivated(), ado.PullRequests[3].Reactivated());
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4 });

        // Nothing changed. The list does not say whether an open pull request got a commit, so the commits of
        // the two open ones are asked for again; the completed and the abandoned one were read after they
        // closed and cost nothing.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 3, 4 });

        // Each open one gets a commit that was written on Monday, before its first. The third is then
        // completed. Both are read at the next sync; at the one after, the third is closed as stored and
        // only the fourth is still asked for.
        closing.Commit(Sha(31), authored: Local(2026, 1, 5, 12)).Completed(Local(2026, 1, 7, 15));
        open.Commit(Sha(41), authored: Local(2026, 1, 5, 13));
        await pipeline.RunAllAsync(["sync"], ["sync"], ["backfill"], ["run", "--sprint", "41"]);

        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 3, 4, 3, 4, 4, 4, 4 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(ado.CommitsAskedFor);

        // Every pull request has its commits, those not asked for again too, and the new commits give the first commit time.
        await Assert.That((await pipeline.QueryAsync<(long, string?)>("SELECT pr_number, earliest_commit FROM first_commit_pr ORDER BY pr_number")).ToArray()).IsEquivalentTo(new (long, string?)[]
        {
            (1L, "2026-01-06T16:00:00.000Z"), (2L, "2026-01-06T16:00:00.000Z"), (3L, "2026-01-05T18:00:00.000Z"), (4L, "2026-01-05T19:00:00.000Z"),
        });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT pr_number, COUNT(*) FROM pull_request_commit GROUP BY pr_number ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, 1L), (2L, 1L), (3L, 2L), (4L, 2L) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (4, 4, 4, "complete") });
    }

    [Test]
    public async Task A_full_answer_with_no_continuation_token_is_kept_as_truncated_and_gives_no_first_commit_time_and_an_answer_one_commit_short_of_full_is_whole()
    {
        // Owner decision D126. The tool asks for 100 commits an answer. This host gives no continuation
        // token, which the vendor's documents do not rule out: the first pull request has 150 commits, of
        // which the host gives 100; the second has exactly 100, which cannot be told from the first; the
        // third has 99.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 3);
        ado.GivesNoTokenForMoreCommits = true;
        AddCommits(ado.PullRequests[0], 149);
        AddCommits(ado.PullRequests[1], 99);
        AddCommits(ado.PullRequests[2], 98);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(ado.Requests.Where(request => request.Path.EndsWith("/commits", StringComparison.Ordinal)).Select(request => request.Query.GetValueOrDefault("$top", "none")).Distinct()).IsEquivalentTo(new[] { "100" });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: truncated", "2: truncated", "3: read" });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT pr_number, COUNT(*) FROM pull_request_commit GROUP BY pr_number ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, 100L), (2L, 100L), (3L, 99L) });

        // The issues of the truncated histories stay issues with a pull request, and have no first commit time.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 3, 1, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "1: missing history", "2: missing history" });
    }

    [Test]
    public async Task A_history_in_several_answers_is_read_to_the_answer_without_a_token_and_is_whole_unless_that_answer_is_full()
    {
        // This host gives a continuation token while there is more. The first pull request has 150 commits:
        // an answer of 100 with a token, then one of 50 without. The earliest was written on Monday and is
        // the last of all. The second has 200: its last answer is full and has no token, so it cannot be
        // shown to be the end (owner decision D126).
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        AddCommits(ado.PullRequests[0], 148);
        ado.PullRequests[0].Commit(Sha(9001), authored: Local(2026, 1, 5, 12));
        AddCommits(ado.PullRequests[1], 199);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(ado.Requests.Where(request => request.Path.EndsWith("/commits", StringComparison.Ordinal)).Select(request => $"{request.Path.Split('/')[^2]}: {request.Query.GetValueOrDefault("continuationToken", "none")}"))
            .IsEquivalentTo(new[] { "1: none", "1: 100", "2: none", "2: 100" });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: truncated" });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT pr_number, COUNT(*) FROM pull_request_commit GROUP BY pr_number ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, 150L), (2L, 200L) });
        await Assert.That((await pipeline.QueryAsync<(long, string?)>("SELECT pr_number, earliest_commit FROM first_commit_pr ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new (long, string?)[] { (1L, "2026-01-05T18:00:00.000Z"), (2L, null) });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "2: missing history" });
    }

    [Test]
    [Arguments("an author without a date")]
    [Arguments("no author")]
    public async Task A_history_with_a_commit_that_has_no_author_time_gives_no_first_commit_time_and_none_is_taken_over_the_rest(string given)
    {
        // Owner decision D127. The second commit of the pull request comes without an author date: with an
        // author that has none, or with no author at all. Its committer date is there, and is not taken for it.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 1);
        _ = given == "no author"
            ? ado.PullRequests[0].CommitWithoutAuthor(Sha(2), committed: Local(2026, 1, 6, 11))
            : ado.PullRequests[0].Commit(Sha(2), authored: null, committed: Local(2026, 1, 6, 11));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, string?)>("SELECT sha, authored FROM pull_request_commit ORDER BY sha")).ToArray())
            .IsEquivalentTo(new (string, string?)[] { (Sha(1), "2026-01-06T16:00:00.000Z"), (Sha(2), null) });
        await Assert.That((await pipeline.QueryAsync<(string, string?)>("SELECT commits, earliest_commit FROM first_commit_pr")).ToArray()).IsEquivalentTo(new (string, string?)[] { ("read", null) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 0, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "1: unusable date" });
    }

    [Test]
    public async Task A_message_about_a_later_answer_of_a_commit_history_does_not_print_the_hosts_continuation_token()
    {
        // The first answer of the pull request's commits gives a continuation token, so a second answer is
        // asked for under it. Nobody knows what Azure DevOps puts into that token: it may name a commit.
        // Here it is "synthetic-token-5ad0", and the second answer is refused.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 1);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(1), request => !request.Query.ContainsKey("continuationToken"), request =>
        {
            var first = StubHttpHandler.Json("""{"count":1,"value":[{"commitId":"5ad0000000000000000000000000000000000001","author":{"date":"2026-01-06T16:00:00Z"}}]}""")(request);
            first.Headers.TryAddWithoutValidation("x-ms-continuationtoken", "synthetic-token-5ad0");
            return first;
        });
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(1), request => request.Query.ContainsKey("continuationToken"), Answer("a refusal"));

        var exit = await pipeline.RunAsync("sync");

        // The token was sent as the host gave it, and the message names the request without it.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(ado.Requests.Where(request => request.Path == FakeAdo.CommitsPath(1)).Select(request => request.Query.GetValueOrDefault("continuationToken", "none"))).IsEquivalentTo(new[] { "none", "synthetic-token-5ad0" });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(1)}&continuationToken=<not shown>.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, failed" });
    }

    [Test]
    public async Task A_commit_ID_is_stored_in_lower_case_however_the_host_writes_it()
    {
        // A commit is one by its SHA, on whichever host it is read: the store keeps one spelling of it. This
        // answer gives the ID in upper case.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithACompletedPullRequest(pipeline, 1);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(1), _ => true,
            StubHttpHandler.Json("""{"count":1,"value":[{"commitId":"5AD0000000000000000000000000000000ABCDEF","author":{"date":"2026-01-06T16:00:00Z"}}]}"""));

        await pipeline.RunAllAsync(["sync"]);

        await Assert.That((await pipeline.QueryAsync<(string, string)>("SELECT sha, authored FROM pull_request_commit")).ToArray())
            .IsEquivalentTo(new[] { ("5ad0000000000000000000000000000000abcdef", "2026-01-06T16:00:00.000Z") });
    }

    [Test]
    [Arguments("a refusal")]
    [Arguments("an unknown shape")]
    [Arguments("a SHA that is none")]
    public async Task A_pull_request_whose_commits_cannot_be_read_is_stored_without_them_with_its_threads_and_the_others_are_read(string how)
    {
        // Five pull requests; the commits of the fifth cannot be read.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 5);
        var unreadable = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(5), _ => unreadable, Answer(how));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The read ends: the host is read, and the console says what was not, quoting nothing of the answer.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps: the commits of a pull request could not be read ({MessageOf(how, 5)}). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n");
        await Assert.That(pipeline.Error.ToString()).DoesNotContain("FAKE-").And.DoesNotContain(Sha(5));
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: read, read", "3: read, read", "4: read, read", "5: read, failed" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_commit WHERE pr_number = 5")).IsEquivalentTo(new[] { 0L });

        // Its threads were read and are stored: its vote is there, and it has its wait.
        await Assert.That((await pipeline.QueryAsync<long>("SELECT DISTINCT pr_number FROM pull_request_event ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { 1L, 2L, 3L, 4L, 5L });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT sample_count FROM pr_timing_per_sprint WHERE sprint_id = '41' AND measure = 'first_code_review'")).ToArray()).IsEquivalentTo(new[] { 5L });

        // Its issue is still an issue with a pull request, and has no first commit time: the history is missing.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 4, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "5: missing history" });

        // The next sync asks for those commits again, though the pull request is closed as stored, and for nothing else of any pull request.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 5 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5 });

        // Once they can be read they are, and the issue has its first commit time.
        unreadable = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: read, read", "3: read, read", "4: read, read", "5: read, read" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_event WHERE pr_number = 5")).ToArray()).IsEquivalentTo(new[] { 1L });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 5, "complete") });
    }

    [Test]
    public async Task A_history_the_store_held_whole_is_removed_when_a_later_read_of_it_fails_and_its_issue_has_no_first_commit_time_until_a_read_succeeds()
    {
        // Owner decision D132. Two issues; the second's pull request is open, so its commits are asked for at
        // every sync. The first run reads both histories whole.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        ado.PullRequests[1].Reactivated();
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, sha FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, Sha(1)), (2L, Sha(2)) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });

        // At the next run Azure DevOps refuses the commits of the open one. Nothing says the history is still
        // what the store holds, so it is not kept: the row says the commits could not be read and has none.
        var refused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(2), _ => refused, Answer("a refusal"));
        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: read, failed" });
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, sha FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, Sha(1)) });

        // The issue is still one with a pull request, and has lost its first commit time until a read succeeds.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 1, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "2: missing history" });

        refused = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, sha FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, Sha(1)), (2L, Sha(2)) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });
    }

    [Test]
    public async Task A_pull_request_whose_threads_cannot_be_read_still_has_its_commits_read_and_its_issue_its_first_commit_time()
    {
        // The threads of the second pull request are refused at every sync. Its commits can be read.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(2), _ => true, Answer("a refusal"));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The commits do not wait for the threads: the pull request is stored without its threads and with its commits.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps: the threads of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {ThreadsCall(2)}.). "
            + "It is stored without them and counted as a pull request whose history was not read; its threads are asked for again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: failed, read" });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });

        // The next run asks for the threads again, which are refused again, and for no commit: the store
        // holds them, and the pull request is written again with them.
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 2 });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: failed, read" });
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, sha, authored FROM pull_request_commit ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { (1L, Sha(1), "2026-01-06T16:00:00.000Z"), (2L, Sha(2), "2026-01-06T16:00:00.000Z") });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });
    }

    [Test]
    public async Task A_commit_history_that_cannot_be_read_counts_toward_the_three_failures_in_a_row_that_stop_the_read()
    {
        // Owner decision D127. Six pull requests: the threads of the third are refused, and the commits of the fourth and the fifth.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 6);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(3), _ => true, Answer("a refusal"));
        foreach (var number in new[] { 4, 5 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // The third failure in a row is the host failing: the read stops, and what was read before it is
        // kept, the two stored without what could not be read among it. The fifth, whose commits were the
        // third failure, is stored too, with its threads and as one whose commits could not be read, though
        // it is new to the store (owner decision D148).
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps: the threads of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {ThreadsCall(3)}.). "
            + "It is stored without them and counted as a pull request whose history was not read; its threads are asked for again at the next sync.\n"
            + $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(4)}.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n"
            + $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(5)}.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n"
            + $"Azure DevOps answered 404 (NotFound) to {CommitsCall(5)}. "
            + "It was the third pull request in a row whose threads or commits could not be read, so the read was stopped. "
            + "The threads of 4 pull requests and the commits of 3 pull requests were read before that and are stored, and the next sync reads the rest. Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: read, read", "3: failed, read", "4: read, failed", "5: read, failed" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // At the next sync the two stored as failed fail again, which says nothing new about the host: only
        // the fifth counts, and the read comes to its end. The commits of the third were read at the first
        // sync, though its threads were refused, and are not asked for again.
        pipeline.Error.GetStringBuilder().Clear();
        await pipeline.RunAllAsync(["sync"]);

        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: read, read", "3: failed, read", "4: read, failed", "5: read, failed", "6: read, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
    }

    [Test]
    public async Task A_pull_request_of_which_both_the_threads_and_the_commits_cannot_be_read_counts_once_among_the_failures_in_a_row()
    {
        // Of the first and the second pull request Azure DevOps refuses both the threads and the commits:
        // four refusals, of two pull requests. The third can be read.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithACompletedPullRequest(pipeline, 3);
        foreach (var number in new[] { 1, 2 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(number), _ => true, Answer("a refusal"));
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // Two pull requests failed one after the other, not three: the read comes to its end.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: failed, failed", "2: failed, failed", "3: read, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
    }

    [Test]
    public async Task A_client_that_gives_up_at_a_commit_history_stops_the_read_keeps_what_was_read_whole_and_the_next_run_reads_only_what_is_left()
    {
        // Five pull requests, read by number. Azure DevOps asks for a wait of an hour when the commits of
        // the third are asked for. The threads of the third are refused as well, just before.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 5);
        var limited = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(3), _ => limited, Answer("a refusal"));
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(3), _ => limited, StubHttpHandler.RateLimited(3600));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // A throttle is the client giving up, never one pull request's failure: the read stops at once. The
        // third pull request is not stored, so nothing says that it is stored without its threads.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps is limiting how often it can be asked: it answered 429 (too many requests) to {CommitsCall(3)} and asked for a wait of more than 5 minutes, or one this tool cannot read. Run the command again later. "
            + "The threads of 2 pull requests and the commits of 2 pull requests were read before that and are stored, and the next sync reads the rest. Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");

        // The two read whole are stored with their commits. The third is not there at all.
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: read, read" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT DISTINCT pr_number FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { 1L, 2L });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // The run still derived and reported. The numbers are of what the store holds and say so.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 2, 2, "partial") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| All issues | 5 | 2 | 2 | 2 | not known |").And.Contains("- The sources of this evidence were not all read for this sprint");

        // The wait is over. The next run asks for the threads and the commits of the three that are left, and of no other.
        limited = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 3, 4, 5 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 3, 4, 5 });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 5, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("were not all read");
    }

    [Test]
    public async Task A_read_that_stops_before_any_commit_history_was_read_says_nothing_of_commits()
    {
        // Two completed pull requests. At the first sync the threads of both are refused, and their commits
        // are read: each is stored with its commits and without its threads.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        var refused = true;
        foreach (var number in new[] { 1, 2 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(number), _ => refused, Answer("a refusal"));
        }

        await pipeline.RunAllAsync(["sync"]);
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: failed, read", "2: failed, read" });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });

        // At the second sync their threads can be read; their commits are held and are not asked for. A
        // third pull request is new, and Azure DevOps asks for a wait of an hour at its threads, before its
        // commits are asked for.
        refused = false;
        ado.AddPullRequest(3, AdoIdentities.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(3), authored: Local(2026, 1, 6, 10)).Completed(Local(2026, 1, 7, 12));
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(3), _ => true, StubHttpHandler.RateLimited(3600));
        pipeline.Error.GetStringBuilder().Clear();

        var exit = await pipeline.RunAsync("sync");

        // Two pull requests were read whole, and of neither a commit in this read: the message says what was read.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps is limiting how often it can be asked: it answered 429 (too many requests) to {ThreadsCall(3)} and asked for a wait of more than 5 minutes, or one this tool cannot read. Run the command again later. "
            + "The threads of 2 pull requests were read before that and are stored, and the next sync reads the rest. Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, read", "2: read, read" });
    }

    [Test]
    public async Task A_pull_request_that_Azure_DevOps_answered_for_ends_a_run_of_failures_though_its_commits_fail_as_they_did_before()
    {
        // Five open pull requests. At the first sync the commits of the second and the fourth are refused;
        // the third lies between them, so that is no run of failures, and both are stored as failed.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 5);
        foreach (var pullRequest in ado.PullRequests)
        {
            pullRequest.Reactivated();
        }

        foreach (var number in new[] { 2, 4 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        await pipeline.RunAllAsync(["sync"]);
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: failed", "3: read", "4: failed", "5: read" });

        // Each is open, so each is read again. Now the threads of the first, the third and the fifth are
        // refused, which is new of each. Between them Azure DevOps answers for the threads of the second
        // and the fourth, whose commits fail as before.
        foreach (var number in new[] { 1, 3, 5 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(number), _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // Three new failures, none of them after another without an answer in between: the read comes to its end.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: failed, read", "2: read, failed", "3: failed, read", "4: read, failed", "5: failed, read" });
    }

    [Test]
    public async Task A_pull_request_that_fails_as_before_and_gets_no_answer_does_not_end_a_run_of_failures()
    {
        // The first, the third and the fifth pull request are open; the second and the fourth are completed.
        // At the first sync the commits of the second and the fourth are refused.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 5);
        foreach (var pullRequest in ado.PullRequests.Where(pullRequest => pullRequest.Number % 2 == 1))
        {
            pullRequest.Reactivated();
        }

        foreach (var number in new[] { 2, 4 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        await pipeline.RunAllAsync(["sync"]);

        // The open ones are read again, and now their threads are refused. The second and the fourth are
        // closed as stored: only their commits are asked for, and fail as before, so Azure DevOps answers
        // for nothing between the three new failures.
        foreach (var number in new[] { 1, 3, 5 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(number), _ => true, Answer("a refusal"));
        }

        pipeline.Error.GetStringBuilder().Clear();
        var exit = await pipeline.RunAsync("sync");

        // The third new failure stops the read: the two that failed as before neither count nor end the run.
        // Nothing was read whole before it, so nothing of this read is stored, and the message does not say otherwise.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Azure DevOps answered 404 (NotFound) to {ThreadsCall(5)}. It was the third pull request in a row whose threads could not be read, so the read was stopped.\n");
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 1" });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: read, failed", "3: read, read", "4: read, failed", "5: read, read" });
    }

    [Test]
    public async Task A_closed_pull_request_whose_title_changes_is_written_again_with_the_keys_it_has_now_and_its_commits_are_not_asked_for_again()
    {
        // Three issues. The first pull request has the first issue's key in its branch; the second has the
        // second issue's key in its title alone. Both are completed, and read.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 3);
        ado.PullRequests[1].OnBranch("synthetic-branch-without-a-key").Titled("FAKE-2: synthetic work");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 3, 3, "complete") });

        // Their titles are edited, which nothing else in the list shows. The first now names the third
        // issue beside its branch's first; the second names no issue any more.
        ado.PullRequests[0].Titled("FAKE-3: synthetic retitling");
        ado.PullRequests[1].Titled("Synthetic title without a key");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Each is stored with the keys found now, and with its commits, which were not asked for again: the
        // second has no key any more and keeps its history all the same (owner decision D122, as it stands
        // from ticket 06 on: every collected pull request has one).
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, route, issue_key FROM pull_request_issue_key ORDER BY pr_number, route")).ToArray())
            .IsEquivalentTo(new[] { (1L, "branch", "FAKE-1"), (1L, "title", "FAKE-3"), (3L, "branch", "FAKE-3") });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 3 });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: read" });
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, sha FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, Sha(1)), (2L, Sha(2)), (3L, Sha(3)) });

        // The first pull request's branch and title disagree now, so it is no issue's; the second issue has none either.
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM first_commit_pr")).ToArray()).IsEquivalentTo(new[] { 3L });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 1, 1, "complete") });
    }

    [Test]
    public async Task Turned_on_over_a_store_filled_without_it_the_next_read_finds_the_keys_of_closed_pull_requests_and_asks_for_their_commits_and_for_no_thread_again()
    {
        // Filled without the setting: two completed pull requests, whose branches hold their issues' keys all the same.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(ado.CommitsAskedFor).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 0" });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit)")).ToArray()).IsEquivalentTo(new[] { (0L, 0L) });

        // Turned on, with the backfill the issue keys need (owner decision D123). Azure DevOps's list is read
        // whole at every read: the two are closed as stored, and are written again for their keys.
        TurnOn(pipeline);
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, route, issue_key FROM pull_request_issue_key ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { (1L, "branch", "FAKE-1"), (2L, "branch", "FAKE-2") });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });
    }

    [Test]
    public async Task Turned_on_over_a_filled_store_three_old_histories_that_cannot_be_read_stop_one_read_and_the_next_read_gets_past_them()
    {
        // Owner decision D134. Six completed pull requests, each with a key in its branch, stored by a run without the evidence.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 6);
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["sync"]);

        // Turned on. Azure DevOps refuses the commits of the first three, at every read. No thread is asked
        // for, since all six are closed as stored: nothing is read whole before the third refusal.
        TurnOn(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        static string StoredWithoutCommits(int number) =>
            $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(number)}.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n";
        var exit = await pipeline.RunAsync("backfill");

        // The third refusal in a row stops the read, and the host is recorded as failed. The three are in the
        // store already, so each is written as one whose commits could not be read; the read says so.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutCommits(1) + StoredWithoutCommits(2) + StoredWithoutCommits(3)
            + $"Azure DevOps answered 404 (NotFound) to {CommitsCall(3)}. It was the third pull request in a row whose threads or commits could not be read, so the read was stopped. "
            + "No pull request was read whole before that. 3 pull requests whose commits could not be read are stored with what was read of them and without those, so that the next sync does not stop at them again; nothing else of this read is stored. "
            + "Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, failed", "2: read, failed", "3: read, failed", "4: read, not read", "5: read, not read", "6: read, not read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // At the next sync the three fail as before, which does not count: the read goes on to the others and ends.
        pipeline.Error.GetStringBuilder().Clear();
        exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(StoredWithoutCommits(1) + StoredWithoutCommits(2) + StoredWithoutCommits(3));
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 1, 2, 3, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, failed", "2: read, failed", "3: read, failed", "4: read, read", "5: read, read", "6: read, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });

        // The one after asks again only for the three, and the sprint has the first commit times of the others.
        exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 1, 2, 3, 4, 5, 6, 1, 2, 3 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (6, 6, 3, "complete") });
    }

    [Test]
    public async Task Turned_on_over_a_filled_store_a_read_that_stops_at_a_held_pull_request_after_others_were_read_stores_it_as_failed_and_says_what_was_read()
    {
        // Owner decision D134. Six completed pull requests, stored with their threads by a run without the evidence.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 6);
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["sync"]);

        // Turned on. The commits of the first can be read; Azure DevOps refuses those of the next three. No
        // thread is asked for, since all six are closed as stored.
        TurnOn(pipeline);
        foreach (var number in new[] { 2, 3, 4 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        static string StoredWithoutCommits(int number) =>
            $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(number)}.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n";
        var exit = await pipeline.RunAsync("backfill");

        // The third refusal in a row stops the read at the fourth pull request. The store holds it, so it is
        // written as one whose commits could not be read, with the two before it and the one read whole.
        // Of that one the commits were read in this read and the threads at an earlier one: the read says
        // that it read the commits of one pull request, and says nothing of threads.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutCommits(2) + StoredWithoutCommits(3) + StoredWithoutCommits(4)
            + $"Azure DevOps answered 404 (NotFound) to {CommitsCall(4)}. It was the third pull request in a row whose threads or commits could not be read, so the read was stopped. "
            + "The commits of 1 pull request were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: read, failed", "3: read, failed", "4: read, failed", "5: read, not read", "6: read, not read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // At the next sync the three fail as before, which does not count, and the read ends.
        pipeline.Error.GetStringBuilder().Clear();
        exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(StoredWithoutCommits(2) + StoredWithoutCommits(3) + StoredWithoutCommits(4));
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 2, 3, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: read, failed", "3: read, failed", "4: read, failed", "5: read, read", "6: read, read" });
    }

    [Test]
    public async Task Turned_on_over_a_filled_store_a_third_failure_in_a_row_that_is_of_threads_still_stores_the_held_pull_requests_whose_commits_were_refused()
    {
        // Owner decision D134. Three pull requests stored by a run without the evidence: two completed, and
        // the third open, so that its threads are asked for at every read.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 3);
        ado.PullRequests[2].Reactivated();
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["sync"]);

        // Turned on. Azure DevOps refuses the commits of the first two and the threads of the third, at every read.
        TurnOn(pipeline);
        foreach (var number in new[] { 1, 2 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(3), _ => true, Answer("a refusal"));
        static string StoredWithoutCommits(int number) =>
            $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(number)}.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n";
        var exit = await pipeline.RunAsync("backfill");

        // The third failure in a row is the third pull request's threads. Nothing was read whole before it.
        // The two the store held whose commits were refused are written as failed all the same; the third
        // is not written, and nothing is said of it but that the read stopped at it.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutCommits(1) + StoredWithoutCommits(2)
            + $"Azure DevOps answered 404 (NotFound) to {ThreadsCall(3)}. It was the third pull request in a row whose threads or commits could not be read, so the read was stopped. "
            + "No pull request was read whole before that. 2 pull requests whose commits could not be read are stored with what was read of them and without those, so that the next sync does not stop at them again; nothing else of this read is stored. "
            + "Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, failed", "2: read, failed", "3: read, not read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // At the next sync the two fail as before, which does not count: the third's threads are one
        // failure, not the third in a row, so the read ends, and the third's commits are read.
        exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 1, 2, 3 });
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, failed", "2: read, failed", "3: failed, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
    }

    [Test]
    public async Task A_first_read_whose_first_three_pull_requests_give_no_commits_stores_them_and_the_next_sync_gets_past_them()
    {
        // Owner decision D148, the final review's finding 1. Five completed pull requests new to the store;
        // their threads can be read, and Azure DevOps refuses the commits of the three lowest numbers.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 5);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        static string StoredWithoutCommits(int number) =>
            $"Azure DevOps: the commits of a pull request could not be read (Azure DevOps answered 404 (NotFound) to {CommitsCall(number)}.). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n";
        const string Events = "SELECT pr_number || ': ' || COUNT(*) FROM pull_request_event WHERE host = 'ado' GROUP BY pr_number ORDER BY pr_number";

        // Sync 1: the third refusal in a row stops the read. The three are stored all the same, each with
        // its threads and as one whose commits could not be read, and the host as one whose last read failed.
        var exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutCommits(1) + StoredWithoutCommits(2) + StoredWithoutCommits(3)
            + $"Azure DevOps answered 404 (NotFound) to {CommitsCall(3)}. It was the third pull request in a row whose threads or commits could not be read, so the read was stopped. "
            + "No pull request was read whole before that. 3 pull requests whose commits could not be read are stored with what was read of them and without those, so that the next sync does not stop at them again; nothing else of this read is stored. "
            + "Until a read of Azure DevOps finishes, a report says that Azure DevOps's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray()).IsEquivalentTo(new[] { "1: read, failed", "2: read, failed", "3: read, failed" });
        var eventsAfterTheFirst = (await pipeline.QueryAsync<string>(Events)).ToArray();
        await Assert.That(eventsAfterTheFirst.Select(line => line.Split(':')[0])).IsEquivalentTo(new[] { "1", "2", "3" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // Sync 2: the three fail as before, which does not count, and the read goes on to the other two and ends.
        pipeline.Error.GetStringBuilder().Clear();
        exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(StoredWithoutCommits(1) + StoredWithoutCommits(2) + StoredWithoutCommits(3));
        await Assert.That((await pipeline.QueryAsync<string>(Histories)).ToArray())
            .IsEquivalentTo(new[] { "1: read, failed", "2: read, failed", "3: read, failed", "4: read, read", "5: read, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });

        // Sync 3, a run: the commits of the three are asked for again, their threads are not, and the events
        // read at the first sync are what PR timing counts.
        exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5 });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 1, 2, 3, 4, 5, 1, 2, 3 });
        await Assert.That((await pipeline.QueryAsync<string>(Events)).Take(3).ToArray()).IsEquivalentTo(eventsAfterTheFirst);
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 2, "complete") });
    }

    [Test]
    public async Task Turned_off_again_the_next_read_writes_each_pull_request_without_keys_and_commits_and_asks_for_nothing_of_the_evidence()
    {
        // Filled with the setting on: a completed pull request and an open one.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        ado.PullRequests[1].Reactivated();
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit)")).ToArray()).IsEquivalentTo(new[] { (2L, 2L) });
        var withTheEvidence = await pipeline.ReadReportAsync(41);

        // Turned off: the next run writes each pull request as a run without the setting writes it, and asks
        // for no commit. Only the open one's threads are asked for, as at any sync.
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 1, 2, 2 });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit)")).ToArray()).IsEquivalentTo(new[] { (0L, 0L) });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: not read", "2: not read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 0" });
        await Assert.That(await pipeline.ReadReportAsync(41)).IsEqualTo(withTheEvidence.Replace("\n" + SectionOf(withTheEvidence), "", StringComparison.Ordinal));

        // Turned on again, with the backfill D123 asks for: the keys and the commits are read anew, and the
        // report is what it was. The backfill asks for the commits of both; the sync of the run after it asks
        // again for those of the second, which is open.
        TurnOn(pipeline);
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 1, 2, 2 });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit)")).ToArray()).IsEquivalentTo(new[] { (2L, 2L) });
        await Assert.That(await pipeline.ReadReportAsync(41)).IsEqualTo(withTheEvidence);
    }

    [Test]
    public async Task A_backfill_under_a_changed_organization_removes_the_keys_and_commits_read_from_the_old_one()
    {
        // Two issues, each with a pull request in the first organization.
        await using var pipeline = new PipelineHarness();
        var ado = AddIssuesEachWithACompletedPullRequest(pipeline, 2);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit)")).ToArray()).IsEquivalentTo(new[] { (2L, 2L) });

        // The setting is pointed at another address. Its pull request 1 is on a branch without a key, and it
        // has no pull request 2; its pull request 3 is the second issue's.
        pipeline.Config["ado"]!["apiUrl"] = "https://ado-other.example.invalid/";
        ado.PullRequests.Clear();
        ado.AddPullRequest(1, AdoIdentities.AuthorTwo, Local(2026, 1, 6, 12)).Commit(Sha(11), authored: Local(2026, 1, 6, 10)).Completed(Local(2026, 1, 7, 12));
        ado.AddPullRequest(3, AdoIdentities.AuthorTwo, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-2-again").Commit(Sha(13), authored: Local(2026, 1, 5, 10)).Completed(Local(2026, 1, 7, 12));
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        // Nothing of the first organization is left: not the key or the commit of its pull request 1, which
        // the other's pull request 1 took the place of with its own commit, nor those of its pull request 2,
        // which went with it.
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (3L, "FAKE-2") });
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, sha FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, Sha(11)), (3L, Sha(13)) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });
    }
}
