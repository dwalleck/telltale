using System.Net;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Which issues a sync asks Jira about their development links when a sprint is active (owner decision D159,
/// follow-up ticket 10): every issue of the active sprint, at every sync, whatever its update time, beside
/// D137's rule for every other issue (read again when its update time has moved, and every issue at a
/// backfill). The active sprint is the board's sprint whose state is active, as that command read the board's
/// sprints. The synthetic hosts are <see cref="FakeJira"/> and <see cref="FakeGitHub"/>. Sprint 41 runs from
/// Monday 5 January to Monday 19 January 2026 and is closed; sprint 42 starts on the 19th at 10:30 and is the
/// active sprint unless a test closes it. The clock stands at Tuesday 3 February 2026, noon.
/// </summary>
public class ActiveSprintDevelopmentLinkTests
{
    /// <summary>The pull requests Jira lists that the store holds, each as its issue and the pull request's number.</summary>
    private const string Links = "SELECT i.issue_key || ' -> ' || l.pr_number FROM jira_pull_request_link l JOIN issue i ON i.issue_id = l.issue_id ORDER BY i.issue_id, l.pr_number";

    /// <summary>The commits Jira lists that the store holds, each as its issue and the SHA.</summary>
    private const string CommitLinks = "SELECT i.issue_key || ' -> ' || l.sha FROM jira_commit_link l JOIN issue i ON i.issue_id = l.issue_id ORDER BY i.issue_id, l.sha";

    /// <summary>What the section says of how current Jira's links to pull requests are while a sprint is active (owner decisions D137 and D159).</summary>
    private const string LinksAsOfWithAnActiveSprint =
        "- Jira's development links are as of each issue's last change in Jira, and those of an issue of the active sprint as of the last sync or backfill that read them: "
        + "they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A pull request linked to an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: "
        + "one linked after the issue's sprint has closed can wait for it.\n";

    /// <summary>The same while no sprint is active.</summary>
    private const string LinksAsOfWithNoActiveSprint =
        "- Jira's development links are as of each issue's last change in Jira: "
        + "they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A pull request linked to an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: "
        + "one linked after the issue's sprint has closed can wait for it.\n";

    /// <summary>What the section says of how current the commits Jira lists are while a sprint is active.</summary>
    private const string CommitsAsOfWithAnActiveSprint =
        "- The commits Jira lists are as of each issue's last change in Jira, as its links to pull requests are, and those of an issue of the active sprint as of the last sync or backfill that read them: "
        + "they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A commit that names an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: "
        + "one made after the issue's sprint has closed can wait for it.\n";

    /// <summary>The same while no sprint is active.</summary>
    private const string CommitsAsOfWithNoActiveSprint =
        "- The commits Jira lists are as of each issue's last change in Jira, as its links to pull requests are: "
        + "they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A commit that names an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: "
        + "one made after the issue's sprint has closed can wait for it.\n";

    /// <summary>
    /// Sprint 41, closed, and sprint 42, active; the evidence turned on and a synthetic GitHub. FAKE-3 is in
    /// sprint 42: created on Monday the 19th at 11:00, it enters Development on Monday the 26th at 09:00.
    /// Jira lists nothing for it yet. Gives the synthetic GitHub, and sprint 42 for a test that closes it.
    /// </summary>
    private static (FakeGitHub GitHub, FakeSprint Sprint42) AddActiveSprintWithFake3(PipelineHarness pipeline)
    {
        pipeline.Jira.AddSprint41();
        var sprint42 = pipeline.Jira.AddSprint42(stillRunning: true);
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        pipeline.Jira.AddIssue("FAKE-3", Local(2026, 1, 19, 11)).AssignedTo(People.One).InSprints(42)
            .Moved(Local(2026, 1, 26, 9), Workflow.Development);
        return (github, sprint42);
    }

    /// <summary>
    /// What a developer does on Tuesday the 27th, without any change to FAKE-3 in Jira: opens pull request 7403,
    /// whose branch name and title hold no key, with one commit written at 10:00. Jira lists the pull request
    /// for FAKE-3, or the commit.
    /// </summary>
    private static void LinkWorkOnTuesday(PipelineHarness pipeline, FakeGitHub github, string what)
    {
        github.AddPullRequest(7403, Accounts.AuthorOne, Local(2026, 1, 27, 11)).Commit(Sha(3), authored: Local(2026, 1, 27, 10));
        if (what == "a pull request")
        {
            pipeline.Jira.LinkPullRequest("FAKE-3", FakeGitHub.PullRequestWebUrl(7403));
        }
        else
        {
            pipeline.Jira.LinkCommit("FAKE-3", Sha(3));
        }
    }

    [Test]
    [Arguments("a pull request")]
    [Arguments("a commit")]
    public async Task An_issue_of_the_active_sprint_is_asked_about_at_every_sync_so_a_link_that_did_not_move_its_update_time_is_seen_at_the_next_one(string what)
    {
        // Owner decision D159, the ticket's example. Monday's sync reads FAKE-3, for which Jira lists nothing.
        await using var pipeline = new PipelineHarness();
        var (github, _) = AddActiveSprintWithFake3(pipeline);
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-3") });

        // On Tuesday Jira lists a pull request or a commit for FAKE-3, and FAKE-3's update time stays at
        // Monday. Wednesday's sync asks about FAKE-3 again because sprint 42 is active, and stores the link.
        LinkWorkOnTuesday(pipeline, github, what);
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["sync"]);

        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-3") });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(what == "a pull request" ? new[] { "FAKE-3 -> 7403" } : []);
        await Assert.That((await pipeline.QueryAsync<string>(CommitLinks)).ToArray()).IsEquivalentTo(what == "a commit" ? new[] { $"FAKE-3 -> {Sha(3)}" } : []);
    }

    [Test]
    public async Task While_the_endpoint_is_gone_the_unchanged_issues_of_the_active_sprint_keep_what_they_held_and_every_sync_ends_with_an_error()
    {
        // Owner decisions D140, D153, D156 and D159. Three issues of the active sprint 42, each with a pull
        // request Jira lists, read by a first sync. Then Jira answers every summary with 404, and nothing
        // changes in Jira: under D137 alone no issue would be asked about.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        pipeline.Jira.AddSprint42(stillRunning: true);
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 19, 11)).AssignedTo(People.One).InSprints(42)
                .Moved(Local(2026, 1, 26, 9), Workflow.Development);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 27, 11)).Commit(Sha(number), authored: Local(2026, 1, 27, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        await pipeline.RunAllAsync(["sync"]);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.NotFound));
        string Kept(string key) =>
            $"Jira: the development links of issue {pipeline.Jira.IdOf(key)} could not be read (Jira answered 404 (NotFound) to GET rest/dev-status/latest/issue/summary?issueId={pipeline.Jira.IdOf(key)}.): "
            + "the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read; that Jira listed no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.\n";
        const string BothUntil = "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.\n";

        // The next sync asks about all three again. Each keeps its link (D156), and the third new failure in a
        // row stops the read, which fails (D140).
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
            + $"Jira answered 404 (NotFound) to GET rest/dev-status/latest/issue/summary?issueId={pipeline.Jira.IdOf("FAKE-3")}. Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose development links could not be read, so the read was stopped. "
            + "The development links of 0 of 3 issues were read before that and are stored, and the next sync reads the rest. " + BothUntil);

        // At the sync after it none of them counts toward three in a row, and three asked with none answered
        // is a failed read (D140, D153). Every issue keeps its link all along.
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
            + "Jira was asked for the development links of 3 issues and gave none of them, so the read of them failed. "
            + "Each is asked about again at the next sync, and the lines above say what the store kept of each. " + BothUntil);
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-2 -> 7402", "FAKE-3 -> 7403" });
    }

    [Test]
    public async Task When_the_client_gives_up_at_an_unchanged_issue_of_the_active_sprint_what_it_held_is_kept()
    {
        // Owner decisions D154 and D159. FAKE-3 is in the active sprint, and Jira lists a pull request for it.
        await using var pipeline = new PipelineHarness();
        var (github, _) = AddActiveSprintWithFake3(pipeline);
        LinkWorkOnTuesday(pipeline, github, "a pull request");
        await pipeline.RunAllAsync(["sync"]);

        // At the next sync FAKE-3 is asked about again, though it has not changed, and the client gives up at it.
        var fake3 = pipeline.Jira.IdOf("FAKE-3");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString()).Contains(
            $"The read stopped at issue {fake3}: the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read; that Jira listed no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.");
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-3 -> 7403" });
    }

    [Test]
    public async Task When_Jira_refuses_an_unchanged_issue_of_the_active_sprint_for_which_it_listed_nothing_that_is_what_is_said_to_be_kept()
    {
        // Review of ticket 10, finding 2. FAKE-3 is in the active sprint, and Jira lists nothing for it. The
        // next sync asks about it again (owner decision D159), and Jira refuses its summary: the store keeps its
        // last read, which listed nothing, and says so, not that links or commits are kept.
        await using var pipeline = new PipelineHarness();
        AddActiveSprintWithFake3(pipeline);
        await pipeline.RunAllAsync(["sync"]);
        var fake3 = pipeline.Jira.IdOf("FAKE-3");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        pipeline.Error.GetStringBuilder().Clear();

        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(0);

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira: the development links of issue {fake3} could not be read (Jira answered 403 (Forbidden) to GET rest/dev-status/latest/issue/summary?issueId={fake3}.): "
            + "that Jira listed no linked pull requests and no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.\n");
    }

    [Test]
    public async Task While_a_sprint_is_active_the_report_says_that_the_links_of_its_issues_are_as_of_the_last_sync_that_read_them()
    {
        // Owner decision D159. FAKE-1 was delivered in sprint 41, which has closed; Jira lists its pull request.
        // FAKE-3 is in the active sprint 42. A run reads both and writes sprint 41's report.
        await using var pipeline = new PipelineHarness();
        var (github, _) = AddActiveSprintWithFake3(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(1), authored: Local(2026, 1, 6, 10));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Each note says how current what it speaks of is for an issue of the active sprint and for any other.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(LinksAsOfWithAnActiveSprint).And.Contains(CommitsAsOfWithAnActiveSprint);
    }

    [Test]
    public async Task With_no_active_sprint_a_sync_asks_about_no_more_issues_than_D137_does_and_the_report_says_so()
    {
        // Owner decisions D137 and D159. Sprints 41 and 42 have both closed. FAKE-1 was delivered in sprint 41
        // and FAKE-2 in sprint 42, and Jira lists a pull request for each. A first run reads both.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var (number, sprint, monday) in new[] { (1, 41L, Local(2026, 1, 5, 9)), (2, 42L, Local(2026, 1, 19, 11)) })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", monday).AssignedTo(People.One).InSprints(sprint)
                .Moved(monday.AddDays(1), Workflow.Development)
                .Moved(monday.AddDays(3), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, monday.AddDays(1).AddHours(3)).Commit(Sha(number), authored: monday.AddDays(1).AddHours(1));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Another pull request is linked to FAKE-2 without moving its update time. The next sync asks about no
        // issue, as under D137 alone, and the link waits for a backfill.
        github.AddPullRequest(7412, Accounts.AuthorOne, Local(2026, 1, 21, 11)).Commit(Sha(12), authored: Local(2026, 1, 21, 10));
        pipeline.Jira.LinkPullRequest("FAKE-2", FakeGitHub.PullRequestWebUrl(7412));
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["run", "--sprint", "42"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-2 -> 7402" });

        // The notes state the rule, and say nothing of an active sprint's issues being as of the last sync.
        var section = SectionOf(await pipeline.ReadReportAsync(42));
        await Assert.That(section).Contains(LinksAsOfWithNoActiveSprint).And.Contains(CommitsAsOfWithNoActiveSprint);
        await Assert.That(section).DoesNotContain("as of the last sync");
    }

    [Test]
    public async Task Only_the_issues_of_the_active_sprint_are_asked_about_again_and_not_once_their_sprint_has_closed()
    {
        // Owner decisions D137 and D159. FAKE-3 is in the active sprint 42 and was delivered on Wednesday the
        // 28th. FAKE-4 is in sprint 43, which has not started; FAKE-5 was delivered in sprint 41, which has
        // closed; FAKE-6 is in no sprint. A first sync reads all four, and Jira lists nothing for any of them.
        await using var pipeline = new PipelineHarness();
        var (github, sprint42) = AddActiveSprintWithFake3(pipeline);
        pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-3").Moved(Local(2026, 1, 28, 9), Workflow.Done);
        pipeline.Jira.AddFutureSprint(43, "Fake Sprint 43", Local(2026, 2, 2, 10), Local(2026, 2, 16, 9));
        pipeline.Jira.AddIssue("FAKE-4", Local(2026, 1, 19, 11)).AssignedTo(People.One).InSprints(43);
        pipeline.Jira.AddIssue("FAKE-5", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        pipeline.Jira.AddIssue("FAKE-6", Local(2026, 1, 19, 11)).AssignedTo(People.One);
        await pipeline.RunAllAsync(["sync"]);
        string[] Ids(params string[] keys) => [.. keys.Select(pipeline.Jira.IdOf)];
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.ToArray()).IsEquivalentTo(Ids("FAKE-3", "FAKE-4", "FAKE-5", "FAKE-6"));

        // A pull request is then linked to each of them in Jira, none moving the issue's update time. The next
        // sync asks about FAKE-3 alone: every other issue keeps D137's rule.
        foreach (var number in new[] { 3, 4, 5, 6 })
        {
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 29, 11)).Commit(Sha(number), authored: Local(2026, 1, 29, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(Ids("FAKE-3"));
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-3 -> 7403" });

        // Sprint 42 closes on Monday 2 February, and another pull request is linked to FAKE-3. The next sync
        // reads the board's sprints, finds none active, and asks about no issue: the link waits for a backfill.
        pipeline.Jira.RemoveSprint(sprint42);
        pipeline.Jira.AddSprint42();
        github.AddPullRequest(7413, Accounts.AuthorOne, Local(2026, 2, 2, 11)).Commit(Sha(13), authored: Local(2026, 2, 2, 10));
        pipeline.Jira.LinkPullRequest("FAKE-3", FakeGitHub.PullRequestWebUrl(7413));
        asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-3 -> 7403" });

        // The backfill asks about every issue, and every link is stored.
        await pipeline.RunAllAsync(["backfill"]);
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-3 -> 7403", "FAKE-3 -> 7413", "FAKE-4 -> 7404", "FAKE-5 -> 7405", "FAKE-6 -> 7406" });
    }
}
