using System.Globalization;
using System.Net;
using System.Text;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Collecting the first-commit evidence from GitHub (first-commit start, ticket 02; owner decisions D119, D120,
/// D122, D126 and D127): which pull requests have their commits asked for, what is kept of a commit, and what a
/// commit history that cannot be read does to the read and to the issue. The reads follow the rules the
/// reviews have. The synthetic host is <see cref="FakeGitHub"/>; sprint 41 runs from Monday 5 January to
/// Monday 19 January 2026, and the run's clock reads 3 February 2026, 18:00 UTC.
/// </summary>
public class FirstCommitCollectionTests
{
    private const string Commits = "SELECT pr_number || ': ' || commits FROM pull_request ORDER BY pr_number";
    private const string HostState = "SELECT state || ', keys ' || issue_keys_read FROM pull_request_host WHERE host = 'github'";

    /// <summary>The delivered issues of sprint 41: how many there are, have an attributed pull request and have a first commit time, and what the numbers rest on.</summary>
    private const string Coverage =
        "SELECT issue_count, attributed_issue_count, first_commit_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    /// <summary>Why each issue without a first commit time has none, by the number its fixture gave it.</summary>
    private const string Reasons = "SELECT p.pr_number || ': ' || e.reason FROM first_commit_issue e JOIN first_commit_pr p ON p.issue_id = e.issue_id WHERE e.reason IS NOT NULL ORDER BY p.pr_number";

    private static readonly DateTimeOffset Now = new(2026, 2, 3, 18, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The evidence turned on, sprint 41, and <paramref name="count"/> issues delivered in it, each with one
    /// pull request numbered as the issue, opened on Tuesday the 6th from a branch that holds the issue's key,
    /// with one commit written that morning and one review. The lowest number was updated last, so the list,
    /// which gives the most recently updated first, gives the pull requests by number.
    /// </summary>
    private static FakeGitHub AddIssuesEachWithAPullRequest(PipelineHarness pipeline, int count)
    {
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in Enumerable.Range(1, count))
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch($"feature/FAKE-{number}-work")
                .Commit(Sha(number), authored: Local(2026, 1, 6, 10))
                .Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 27 - number, 12));
        }

        return github;
    }

    private static Func<StubRequest, HttpResponseMessage> Answer(string how) => how switch
    {
        "a refusal" => StubHttpHandler.Json("""{"message":"Synthetic refusal naming fake-author-one"}""", HttpStatusCode.NotFound),
        "an unknown shape" => StubHttpHandler.Json("""{"commits":"Synthetic text of another shape naming fake-author-one"}"""),
        "a SHA that is none" => StubHttpHandler.Json("""[{"sha":"Synthetic text naming fake-author-one","commit":{"author":{"date":"2026-01-06T16:00:00Z"}}}]"""),
        _ => throw new ArgumentOutOfRangeException(nameof(how)),
    };

    private static string MessageOf(string how, int number) => how switch
    {
        "a refusal" => $"GitHub answered 404 (NotFound) to GET repos/fake-org/fake-sample/pulls/{number}/commits?per_page=100.",
        "an unknown shape" => "GitHub's pull request commits answered in a shape this tool does not understand (InvalidOperationException).",
        _ => "GitHub's pull request commits answered in a shape this tool does not understand (FormatException).",
    };

    [Test]
    public async Task Only_a_pull_request_whose_branch_holds_a_key_of_a_configured_project_has_a_key_stored_and_every_pull_request_has_its_commits_asked_for()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 1);

        // Two more pull requests: one on a branch without any key, one on a branch with text of a key's shape
        // that names no configured project. And one whose key is typed in lower case, with an underscore after it.
        github.AddPullRequest(2, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).Commit(Sha(2), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(3, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).OnBranch("other-1/utf-8-fix").Commit(Sha(3), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(4, Accounts.AuthorTwo, Local(2026, 1, 7, 12)).OnBranch("bugfix/fake-1_cleanup").Commit(Sha(4), authored: Local(2026, 1, 7, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The key is kept as Jira spells it, with where it was found, and nothing else of a branch name is.
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, route, issue_key FROM pull_request_issue_key ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { (1L, "branch", "FAKE-1"), (4L, "branch", "FAKE-1") });

        // The commits are asked for of every pull request, also of the two without a key (owner decision
        // D122, as it stands from ticket 06 on); only the two with the key are the issue's.
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4 });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: read", "4: read" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT DISTINCT pr_number FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { 1L, 2L, 3L, 4L });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT attributed_pr_count, opened_by_delivery_pr_count FROM first_commit_issue")).ToArray()).IsEquivalentTo(new[] { (2L, 2L) });

        // The next sync finds every pull request as stored, and asks for no commit.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4 });
    }

    [Test]
    [Arguments("a null title", "branch")]
    [Arguments("no title", "branch")]
    [Arguments("a title that is a number", "branch")]
    [Arguments("a null source branch", "title")]
    [Arguments("no source branch", "title")]
    public async Task A_list_entry_without_a_text_title_or_source_branch_gives_no_key_by_it_and_is_read_like_any_other(string given, string routeLeft)
    {
        // GitHub's schema gives both as text, and without the evidence neither is read. This entry has one of
        // them in another shape, and the other holds the issue's key: it is read as Azure DevOps reads such an
        // entry (AdoFirstCommitCollectionTests), and fails nothing else of the read.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 1);
        var pullRequest = github.PullRequests.Single().Titled("FAKE-1: synthetic work");
        pullRequest.ServedAs(given switch
        {
            "a null title" => entry => entry["title"] = null,
            "no title" => entry => entry.Remove("title"),
            "a title that is a number" => entry => entry["title"] = 7401,
            "a null source branch" => entry => entry["head"]!["ref"] = null,
            _ => entry => entry.Remove("head"),
        });

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The read ends, the pull request is stored with its reviews and its commits, and the member that is there gives its key.
        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request")).ToArray()).IsEquivalentTo(new[] { "1: read, read" });
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, route, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (1L, routeLeft, "FAKE-1") });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    [Arguments("a refusal")]
    [Arguments("an unknown shape")]
    [Arguments("a SHA that is none")]
    public async Task A_pull_request_whose_commits_cannot_be_read_is_stored_without_them_with_its_reviews_and_the_others_are_read(string how)
    {
        // Five pull requests, two a page; the fifth, whose commits cannot be read, is on the last page.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 5);
        github.PageSize = 2;
        var unreadable = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(5), _ => unreadable, Answer(how));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The read ends: the host is read, and the console says what was not, quoting nothing of the answer.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"GitHub: the commits of a pull request could not be read ({MessageOf(how, 5)}). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n");
        await Assert.That(pipeline.Error.ToString()).DoesNotContain("FAKE-").And.DoesNotContain(Sha(5));
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: read", "4: read", "5: failed" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });

        // Its reviews were read before its commits were asked for, and are stored: it has its wait.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history FROM pull_request WHERE pr_number = 5")).ToArray()).IsEquivalentTo(new[] { "5: read" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT sample_count FROM pr_timing_per_sprint WHERE sprint_id IS NULL AND measure = 'first_code_review'")).ToArray()).IsEquivalentTo(new[] { 5L });

        // Its issue is still an issue with a pull request, and has no first commit time: the history is missing.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 4, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "5: missing history" });

        // The next sync stops at the first page, on which nothing is new, and still asks for those commits
        // again, and for nothing else of any pull request.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 5 });
        await Assert.That(github.ReviewsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5 });
        await Assert.That(github.PullRequestPagesAsked).IsEquivalentTo(new[] { "1", "2", "3", "1" });

        // Once they can be read they are, and the issue has its first commit time.
        unreadable = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: read", "4: read", "5: read" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 5, "complete") });
    }

    [Test]
    public async Task A_commit_history_that_cannot_be_read_counts_toward_the_three_failures_in_a_row_that_stop_the_read()
    {
        // Owner decision D127. Six pull requests: the reviews of the third are refused, and the commits of the fourth and the fifth.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 6);
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls/3/reviews", _ => true, Answer("a refusal"));
        foreach (var number in new[] { 4, 5 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // The third failure in a row is the host failing: the read stops, and what was read before it is
        // kept, the two stored without what could not be read among it.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).EndsWith(
            "GitHub answered 404 (NotFound) to GET repos/fake-org/fake-sample/pulls/5/commits?per_page=100. "
            + "It was the third pull request in a row whose reviews or commits could not be read, so the read was stopped. "
            + "The reviews of 3 of 6 pull requests and the commits of 3 of 6 were read before that and are stored, and the next sync reads the rest. Until a read of GitHub finishes, a report says that GitHub's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: read, read", "3: failed, read", "4: read, failed" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // At the next sync the two stored as failed fail again, which says nothing new about the host: only
        // the fifth counts, and the read comes to its end. The commits of the third were read at the first
        // sync, though its reviews were refused, and are not asked for again.
        pipeline.Error.GetStringBuilder().Clear();
        await pipeline.RunAllAsync(["sync"]);

        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: read, read", "3: failed, read", "4: read, failed", "5: read, failed", "6: read, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
    }

    [Test]
    public async Task A_limit_used_up_at_a_commit_history_stops_the_read_keeps_what_was_read_whole_and_the_next_run_reads_only_what_is_left()
    {
        // Five pull requests, read by number. The limit is used up when the commits of the third are asked for, for an hour.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 5);
        var limited = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(3), _ => limited, _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"message":"Synthetic rate limit message naming fake-author-one"}""", Encoding.UTF8, "application/json") };
            response.Headers.TryAddWithoutValidation("x-ratelimit-remaining", "0");
            response.Headers.TryAddWithoutValidation("x-ratelimit-reset", Now.AddHours(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            return response;
        });

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // A used-up limit is the client giving up, never one pull request's failure: the read stops at once.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            "GitHub's rate limit is used up: it answered 403 (Forbidden) to GET repos/fake-org/fake-sample/pulls/3/commits?per_page=100 and takes requests again at 2026-02-03 19:00:00 UTC. Run the command again after that. "
            + "The reviews of 2 of 5 pull requests and the commits of 2 of 5 were read before that and are stored, and the next sync reads the rest. Until a read of GitHub finishes, a report says that GitHub's figures rest on a read that failed.\n");

        // The two read whole are stored with their commits. The third is not there at all, though its
        // reviews had been read: a pull request counts as read only with everything asked of it.
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT DISTINCT pr_number FROM pull_request_event ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { 1L, 2L });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // The run still derived and reported. The numbers are of what the store holds and say so: the
        // section is marked as not resting on a full read.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 2, 2, "partial") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| All issues | 5 | 2 | 2 | 2 | not known | not known | not known |\n").And.Contains("- The sources of this evidence were not all read for this sprint");

        // The limit is lifted. The next run asks for the reviews and the commits of the three that are left, and of no other.
        limited = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 3, 4, 5 });
        await Assert.That(github.ReviewsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 3, 4, 5 });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 5, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("were not all read");
    }

    [Test]
    public async Task A_list_of_exactly_250_commits_is_kept_as_truncated_and_gives_no_first_commit_time_and_one_of_249_is_whole()
    {
        // Owner decision D126: GitHub lists at most 250 commits of a pull request, so a list of 250 cannot be
        // shown to be whole. The first pull request has 251 commits, of which the host gives 250; the second has 249.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 2);
        foreach (var (pullRequest, more) in new[] { (github.PullRequests[0], 250), (github.PullRequests[1], 248) })
        {
            foreach (var index in Enumerable.Range(0, more))
            {
                pullRequest.Commit(Sha((pullRequest.Number * 1000) + index), authored: Local(2026, 1, 6, 11));
            }
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: truncated", "2: read" });
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT pr_number, COUNT(*) FROM pull_request_commit GROUP BY pr_number ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, 250L), (2L, 249L) });

        // The issue of the truncated history stays an issue with a pull request, and has no first commit time.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 1, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "1: missing history" });

        // The host would give the same 250 again, so the next sync does not ask.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(github.CommitsAskedFor.Count(number => number == 1)).IsEqualTo(3);
    }

    [Test]
    [Arguments("an author without a date")]
    [Arguments("no author")]
    public async Task A_history_with_a_commit_that_has_no_author_time_gives_no_first_commit_time_and_none_is_taken_over_the_rest(string given)
    {
        // Owner decision D127. The second commit of the pull request comes without an author date: GitHub
        // may give the commit's author without one, or give no author at all.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 1);
        _ = given == "no author"
            ? github.PullRequests[0].CommitWithoutAuthor(Sha(2), committed: Local(2026, 1, 6, 11))
            : github.PullRequests[0].Commit(Sha(2), authored: null, committed: Local(2026, 1, 6, 11));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, string?)>("SELECT sha, authored FROM pull_request_commit ORDER BY sha")).ToArray())
            .IsEquivalentTo(new (string, string?)[] { (Sha(1), "2026-01-06T16:00:00.000Z"), (Sha(2), null) });
        await Assert.That((await pipeline.QueryAsync<(string, string?)>("SELECT commits, earliest_commit FROM first_commit_pr")).ToArray()).IsEquivalentTo(new (string, string?)[] { ("read", null) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 0, "complete") });
        await Assert.That((await pipeline.QueryAsync<string>(Reasons)).ToArray()).IsEquivalentTo(new[] { "1: unusable date" });
    }

    [Test]
    public async Task A_pull_request_written_again_for_its_reviews_alone_keeps_the_commits_the_store_holds_and_they_are_not_asked_for_again()
    {
        // The Ops team's members cannot be read at the first sync, so no review is read: the pull request is
        // stored as one whose reviews were not read, with its commits, which do not depend on the team.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 1);
        var rosterUnreadable = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, "/api/v3/orgs/fake-org/teams/fake-ops/members", _ => rosterUnreadable, Answer("a refusal"));
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT history || ', ' || commits FROM pull_request")).ToArray()).IsEquivalentTo(new[] { "not read, read" });

        // At the next sync the team is read. The list entry is as stored, so only the reviews are asked for,
        // and the row is written again with them: its commits are the ones the store held.
        rosterUnreadable = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<string>("SELECT history || ', ' || commits FROM pull_request")).ToArray()).IsEquivalentTo(new[] { "read, read" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1 });
        await Assert.That((await pipeline.QueryAsync<(string, string)>("SELECT sha, authored FROM pull_request_commit")).ToArray()).IsEquivalentTo(new[] { (Sha(1), "2026-01-06T16:00:00.000Z") });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    public async Task A_backfill_under_a_changed_GitHub_address_removes_the_keys_and_commits_read_from_the_old_one()
    {
        // Two issues, each with a pull request on the first server.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 2);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit)")).ToArray()).IsEquivalentTo(new[] { (2L, 2L) });

        // The setting is pointed at another server. Its pull request 1 is on a branch without a key, and it
        // has no pull request 2; its pull request 3 is the second issue's.
        pipeline.Config["github"]!["apiUrl"] = "https://github-other.example.invalid/api/v3/";
        github.PullRequests.Clear();
        github.AddPullRequest(1, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).Commit(Sha(11), authored: Local(2026, 1, 6, 10));
        github.AddPullRequest(3, Accounts.AuthorTwo, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-2-again").Commit(Sha(13), authored: Local(2026, 1, 5, 10));
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        // Nothing of the first server is left: not the key or the commit of its pull request 1, which the
        // other server's pull request 1 took the place of with its own commit, nor those of its pull request
        // 2, which went with it.
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (3L, "FAKE-2") });
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, sha FROM pull_request_commit ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { (1L, Sha(11)), (3L, Sha(13)) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });
    }

    [Test]
    public async Task The_first_sync_with_the_setting_turned_on_reads_the_whole_list_finds_the_key_on_its_last_page_and_asks_for_every_stored_pull_requests_commits()
    {
        // Three pull requests, two a page, filled without the setting. The two updated last are on branches
        // without a key; the one with the issue's key is on the second page.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 1);
        github.PageSize = 2;
        github.AddPullRequest(2, Accounts.AuthorTwo, Local(2026, 1, 28, 12));
        github.AddPullRequest(3, Accounts.AuthorTwo, Local(2026, 1, 29, 12));
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(github.PullRequestPagesAsked).IsEquivalentTo(new[] { "1", "2" });

        // Turned on. Every stored pull request lacks its commits, so every page has something new and the
        // list is read to its end: the key on the second page is found. (That the list is read whole also
        // where a page has nothing new is what records the start date: see the test after this one.)
        TurnOn(pipeline);
        await pipeline.RunAllAsync(["sync"]);

        await Assert.That(github.PullRequestPagesAsked).IsEquivalentTo(new[] { "1", "2", "1", "2" });
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (1L, "FAKE-1") });

        // Every stored pull request has its commits asked for at that sync, with or without a key (owner decision D122).
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3 });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });

        // Once a read with the setting on has ended, a sync stops at the first page with nothing new again.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(github.PullRequestPagesAsked).IsEquivalentTo(new[] { "1", "2", "1", "2", "1" });
    }

    [Test]
    [Arguments("2026-01-01")]
    [Arguments(null)]
    public async Task The_first_sync_with_the_setting_turned_on_reads_every_whole_list_so_a_start_date_moved_back_or_taken_out_counts_from_then_on(string? movedTo)
    {
        // The review's case (finding 2). Filled without the setting and from 20 January: pull request 2,
        // opened on the 21st, is in the store, and pull request 1, last active on the 7th, is not.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        var github = FakeGitHub.For(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        github.AddPullRequest(1, Accounts.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 6, 10)).Merged(Local(2026, 1, 7, 12));
        github.AddPullRequest(2, Accounts.AuthorTwo, Local(2026, 1, 21, 12)).Commit(Sha(2), authored: Local(2026, 1, 21, 10));
        pipeline.Config["github"]!["collectFrom"] = "2026-01-20";
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT (SELECT GROUP_CONCAT(pr_number) FROM pull_request) || ' from ' || SUBSTR(collect_from, 1, 10) FROM pull_request_host")).ToArray())
            .IsEquivalentTo(new[] { "2 from 2026-01-20" });

        // The setting is turned on, and the start date is moved back or taken out. The first sync with the
        // setting on reads every whole list, as a backfill does, so everything from the configured date on
        // is in the store afterwards, and that date is the one recorded: a sprint between the two dates
        // then rests on a host read whole for it (owner decision D124). A sync that only stopped where
        // nothing is new would have to keep the later date.
        TurnOn(pipeline);
        if (movedTo is null)
        {
            pipeline.Config["github"]!.AsObject().Remove("collectFrom");
        }
        else
        {
            pipeline.Config["github"]!["collectFrom"] = movedTo;
        }

        await pipeline.RunAllAsync(["sync"]);

        await Assert.That((await pipeline.QueryAsync<string>("SELECT (SELECT GROUP_CONCAT(pr_number) FROM (SELECT pr_number FROM pull_request ORDER BY pr_number)) || ' from ' || COALESCE(SUBSTR(collect_from, 1, 10), 'no date') FROM pull_request_host")).ToArray())
            .IsEquivalentTo(new[] { $"1,2 from {movedTo ?? "no date"}" });
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (1L, "FAKE-1") });
    }

    [Test]
    public async Task A_pull_request_without_a_key_whose_commits_could_not_be_read_is_asked_for_them_again_though_the_next_sync_stops_before_its_page()
    {
        // The review's finding 4. Three pull requests, two a page. The third is on a branch without a key
        // and was updated first, so it is alone on the second page. GitHub refuses its commits at the first sync.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 3);
        github.PageSize = 2;
        github.PullRequests[2].OnBranch("synthetic-branch-without-a-key");
        var refused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(3), _ => refused, Answer("a refusal"));
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"GitHub: the commits of a pull request could not be read ({MessageOf("a refusal", 3)}). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: failed" });

        // The next sync stops at the first page, on which nothing is new, and never lists the third pull
        // request. Its commits are asked for all the same, as the message said, and it needs no key for that
        // (owner decision D122): while its history is missing, no search for a commit can come to "none".
        refused = false;
        await pipeline.RunAllAsync(["sync"]);

        await Assert.That(string.Join(", ", github.PullRequestPagesAsked)).IsEqualTo("1, 2, 1");
        await Assert.That(string.Join(", ", github.CommitsAskedFor)).IsEqualTo("1, 2, 3, 3");
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: read", "3: read" });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_commit WHERE pr_number = 3")).IsEquivalentTo(new[] { 1L });
    }

    [Test]
    public async Task A_history_the_store_held_whole_is_removed_when_a_later_read_of_it_fails_and_the_pair_comes_back_with_the_next_read_that_succeeds()
    {
        // Owner decision D132. The defining case is read whole: the abandoned first attempt gives the first
        // commit time, 72 hours before the first work-status entry.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        const string Pair = "SELECT first_commit_issue_count, pair_count, median_offset_hours FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'brief start'";
        const string StoredOfTheFirstAttempt = "SELECT p.commits || ', ' || (SELECT COUNT(*) FROM pull_request_commit c WHERE c.pr_number = p.pr_number) FROM pull_request p WHERE p.pr_number = 7301";
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(StoredOfTheFirstAttempt)).ToArray()).IsEquivalentTo(new[] { "read, 3" });
        await Assert.That((await pipeline.QueryAsync<(long?, long?, double?)>(Pair)).ToArray()).IsEquivalentTo(new (long?, long?, double?)[] { (1, 1, -72d) });

        // The first attempt changes: it gets a review, so its commits are asked for again, and now GitHub refuses them.
        github.PullRequests.Single(pullRequest => pullRequest.Number == FirstAttempt).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 20, 12));
        var unreadable = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(FirstAttempt), _ => unreadable, Answer("a refusal"));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The pull request has changed, so the stored history may no longer be its history: it is removed,
        // not kept. The issue has no first commit time and no pair, and its report has no offset.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"GitHub: the commits of a pull request could not be read ({MessageOf("a refusal", FirstAttempt)}). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(StoredOfTheFirstAttempt)).ToArray()).IsEquivalentTo(new[] { "failed, 0" });
        await Assert.That((await pipeline.QueryAsync<(long?, long?, double?)>(Pair)).ToArray()).IsEquivalentTo(new (long?, long?, double?)[] { (0, 0, null) });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT COALESCE(reason, 'none') FROM first_commit_issue")).ToArray()).IsEquivalentTo(new[] { "missing history" });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("-72.0");

        // The next read that succeeds brings the history, the first commit time and the pair back.
        unreadable = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<string>(StoredOfTheFirstAttempt)).ToArray()).IsEquivalentTo(new[] { "read, 3" });
        await Assert.That((await pipeline.QueryAsync<(long?, long?, double?)>(Pair)).ToArray()).IsEquivalentTo(new (long?, long?, double?)[] { (1, 1, -72d) });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("-72.0 hours");
    }

    [Test]
    public async Task A_pull_request_whose_reviews_and_commits_both_fail_counts_once_toward_the_failures_in_a_row()
    {
        // Three pull requests. GitHub refuses the reviews and the commits of the first and of the second:
        // four requests fail in a row, of two pull requests. The third can be read.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithAPullRequest(pipeline, 3);
        foreach (var number in new[] { 1, 2 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls/{number}/reviews", _ => true, Answer("a refusal"));
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // Two pull requests failed, not three: the read is not stopped, and each is stored without what could not be read.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: failed, failed", "2: failed, failed", "3: read, read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(string.Concat(new[] { 1, 2 }.Select(number =>
            $"GitHub: the reviews of a pull request could not be read (GitHub answered 404 (NotFound) to GET repos/fake-org/fake-sample/pulls/{number}/reviews?per_page=100.). "
            + "It is stored without them and counted as a pull request whose history was not read; its reviews are asked for again at the next sync.\n"
            + $"GitHub: the commits of a pull request could not be read ({MessageOf("a refusal", number)}). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n")));
    }

    [Test]
    public async Task A_pull_request_left_out_because_the_limit_was_used_up_at_its_commits_is_not_said_to_be_stored_without_its_reviews()
    {
        // Five pull requests, read by number. The reviews of the second are refused, and so are those of the
        // third; then the limit is used up when the commits of the third are asked for, for an hour.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithAPullRequest(pipeline, 5);
        foreach (var number in new[] { 2, 3 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls/{number}/reviews", _ => true, Answer("a refusal"));
        }

        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(3), _ => true, _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = new StringContent("""{"message":"Synthetic rate limit message naming fake-author-one"}""", Encoding.UTF8, "application/json") };
            response.Headers.TryAddWithoutValidation("x-ratelimit-remaining", "0");
            response.Headers.TryAddWithoutValidation("x-ratelimit-reset", Now.AddHours(1).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
            return response;
        });

        var exit = await pipeline.RunAsync("sync");

        // The second is stored without its reviews, and the console says so. The third is not stored at
        // all: nothing says it is stored without its reviews, which would be said of no row in the store.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: failed, read" });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            "GitHub: the reviews of a pull request could not be read (GitHub answered 404 (NotFound) to GET repos/fake-org/fake-sample/pulls/2/reviews?per_page=100.). "
            + "It is stored without them and counted as a pull request whose history was not read; its reviews are asked for again at the next sync.\n"
            + "GitHub's rate limit is used up: it answered 403 (Forbidden) to GET repos/fake-org/fake-sample/pulls/3/commits?per_page=100 and takes requests again at 2026-02-03 19:00:00 UTC. Run the command again after that. "
            + "The reviews of 1 of 5 pull requests and the commits of 2 of 5 were read before that and are stored, and the next sync reads the rest. Until a read of GitHub finishes, a report says that GitHub's figures rest on a read that failed.\n");
    }

    [Test]
    public async Task A_pull_request_whose_reviews_cannot_be_read_still_has_its_commits_read_and_its_issue_its_first_commit_time()
    {
        // The reviews of the second pull request are refused at every sync. Its commits can be read.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 2);
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls/2/reviews", _ => true, Answer("a refusal"));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The commits do not wait for the reviews: the pull request is stored without its reviews and with its commits.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: failed, read" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });

        // The next sync asks for the reviews again, which are refused again, and for no commit: the store holds them.
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(github.ReviewsAskedFor).IsEquivalentTo(new[] { 1, 2, 2 });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: read, read", "2: failed, read" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 2, 2, "complete") });
    }

    [Test]
    public async Task A_pull_request_that_GitHub_answered_for_ends_a_run_of_failures_though_its_commits_fail_as_they_did_before()
    {
        // Five pull requests. At the first sync the commits of the second and the fourth are refused; the
        // third lies between them, so that is no run of failures, and both are stored as failed.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 5);
        foreach (var number in new[] { 2, 4 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        await pipeline.RunAllAsync(["sync"]);
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: read", "2: failed", "3: read", "4: failed", "5: read" });

        // Every pull request gets a review, so each is read again. Now the reviews of the first, the third
        // and the fifth are refused, which is new of each. Between them GitHub answers for the reviews of
        // the second and the fourth, whose commits fail as before.
        foreach (var pullRequest in github.PullRequests)
        {
            pullRequest.Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 30, 12).AddMinutes(-pullRequest.Number));
        }

        foreach (var number in new[] { 1, 3, 5 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls/{number}/reviews", _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // Three new failures, none of them after another without an answer in between: the read comes to its end.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT pr_number || ': ' || history || ', ' || commits FROM pull_request ORDER BY pr_number")).ToArray())
            .IsEquivalentTo(new[] { "1: failed, read", "2: read, failed", "3: failed, read", "4: read, failed", "5: failed, read" });
    }

    [Test]
    public async Task A_pull_request_that_fails_as_before_and_gets_no_answer_does_not_end_a_run_of_failures()
    {
        // The rule the reviews have. At the first sync the commits of the second and the fourth are refused.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 5);
        foreach (var number in new[] { 2, 4 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        await pipeline.RunAllAsync(["sync"]);

        // The first, the third and the fifth get a review and are read again, and their reviews are refused.
        // The second and the fourth are as stored: only their commits are asked for, and fail as before, so
        // GitHub answers for nothing between the three new failures.
        foreach (var pullRequest in github.PullRequests.Where(pullRequest => pullRequest.Number % 2 == 1))
        {
            pullRequest.Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 30, 12).AddMinutes(-pullRequest.Number));
            pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls/{pullRequest.Number}/reviews", _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        // The third new failure stops the read: the two that failed as before neither count nor end the run.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).Contains(
            "GitHub answered 404 (NotFound) to GET repos/fake-org/fake-sample/pulls/5/reviews?per_page=100. "
            + "It was the third pull request in a row whose reviews could not be read, so the read was stopped.");
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 1" });
    }

    [Test]
    public async Task A_key_typed_with_a_leading_zero_is_no_key_alone_and_does_not_disturb_the_right_key_beside_it()
    {
        // Owner decision D130. The first pull request's branch has only the first issue's key with a zero
        // before its number; the second's has the second issue's key and, after it, the same key with a zero.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 2);
        github.PullRequests[0].OnBranch("feature/fake-01-work");
        github.PullRequests[1].OnBranch("FAKE-2/fake-02-retry");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Alone it is no key: no key is stored for the pull request, and the first issue has no pull
        // request. Beside the right key it is nothing: the second pull request is the second issue's. The
        // commits of both are asked for, as of every pull request (owner decision D122).
        await Assert.That((await pipeline.QueryAsync<(long, string)>("SELECT pr_number, issue_key FROM pull_request_issue_key")).ToArray()).IsEquivalentTo(new[] { (2L, "FAKE-2") });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2 });
        await Assert.That((await pipeline.QueryAsync<(string, long)>("SELECT i.issue_key, e.attributed_pr_count FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_key")).ToArray())
            .IsEquivalentTo(new[] { ("FAKE-1", 0L), ("FAKE-2", 1L) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (2, 1, 1, "complete") });
    }

    [Test]
    public async Task Turned_on_over_a_filled_store_three_old_histories_that_cannot_be_read_stop_one_read_which_stores_all_three_as_failed_and_the_next_reads_get_past_them()
    {
        // Owner decision D134, on GitHub. Six pull requests with their reviews, stored by a run without the evidence.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithAPullRequest(pipeline, 6);
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["sync"]);

        // Turned on. GitHub refuses the commits of the first three, at every read. No review is asked for,
        // since every list entry is as stored.
        TurnOn(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        static string StoredWithoutCommits(int number) =>
            $"GitHub: the commits of a pull request could not be read ({MessageOf("a refusal", number)}). "
            + "It is stored without them, so it gives no first commit time; its commits are asked for again at the next sync.\n";
        var exit = await pipeline.RunAsync("backfill");

        // The third refusal in a row stops the read, and the host is recorded as failed. All three are in the
        // store already, so each is written as one whose commits could not be read: also the one the read
        // stopped at. The sentence on what was read speaks of commits alone, since no review was asked for.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutCommits(1) + StoredWithoutCommits(2) + StoredWithoutCommits(3)
            + $"{MessageOf("a refusal", 3)} It was the third pull request in a row whose reviews or commits could not be read, so the read was stopped. "
            + "The commits of 0 of 6 pull requests were read before that and are stored, and the next sync reads the rest. Until a read of GitHub finishes, a report says that GitHub's figures rest on a read that failed.\n");
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3 });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: failed", "2: failed", "3: failed", "4: not read", "5: not read", "6: not read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "failed, keys 0" });

        // At the next sync the three fail as before, which does not count: the read goes on to the others and ends.
        pipeline.Error.GetStringBuilder().Clear();
        exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(StoredWithoutCommits(1) + StoredWithoutCommits(2) + StoredWithoutCommits(3));
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 1, 2, 3, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: failed", "2: failed", "3: failed", "4: read", "5: read", "6: read" });
        await Assert.That((await pipeline.QueryAsync<string>(HostState)).ToArray()).IsEquivalentTo(new[] { "read, keys 1" });

        // The one after asks again only for the three, and the sprint has the first commit times of the others.
        exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 1, 2, 3, 4, 5, 6, 1, 2, 3 });
        await Assert.That(github.ReviewsAskedFor).IsEquivalentTo(new[] { 1, 2, 3, 4, 5, 6 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (6, 6, 3, "complete") });
    }

    [Test]
    public async Task A_read_that_stops_at_the_commits_of_a_new_pull_request_does_not_store_it()
    {
        // Owner decision D134 is of a pull request the store already holds. Three pull requests, new to the
        // store, whose commits are refused: the third stops the read and is left out, row and all, so the
        // next read finds it new and asks for everything of it.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithAPullRequest(pipeline, 3);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(number), _ => true, Answer("a refusal"));
        }

        var exit = await pipeline.RunAsync("sync");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).EndsWith(
            "It was the third pull request in a row whose reviews or commits could not be read, so the read was stopped. "
            + "The reviews of 2 of 3 pull requests and the commits of 0 of 3 were read before that and are stored, and the next sync reads the rest. Until a read of GitHub finishes, a report says that GitHub's figures rest on a read that failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Commits)).ToArray()).IsEquivalentTo(new[] { "1: failed", "2: failed" });
    }
}
