using System.Net;
using System.Net.Http.Headers;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Reading Jira's development links (first-commit start, ticket 03; owner decisions D121 and D122): which
/// issues are asked about, what a read that fails keeps and loses, and what the store and the report then say.
/// The endpoint is one Atlassian treats as internal, so every way it can go wrong is a source that was not
/// read and never an issue without links. The synthetic hosts are <see cref="FakeJira"/> and
/// <see cref="FakeGitHub"/>; sprint 41 runs from Monday 5 January to Monday 19 January 2026.
/// </summary>
public class DevelopmentLinkCollectionTests
{
    /// <summary>The delivered issues of sprint 41: how many there are, have an attributed pull request and have a first commit time, and what the numbers rest on.</summary>
    private const string Coverage =
        "SELECT issue_count, attributed_issue_count, first_commit_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    /// <summary>What the store holds of each issue's development links, by the issue's key.</summary>
    private const string LinkReads =
        "SELECT i.issue_key || ': ' || r.state || ', outside ' || r.outside_scope FROM jira_link_read r JOIN issue i ON i.issue_id = r.issue_id ORDER BY i.issue_id";

    /// <summary>The links the store holds, each as its issue and the number of the pull request it names.</summary>
    private const string Links = "SELECT i.issue_key || ' -> ' || l.pr_number FROM jira_pull_request_link l JOIN issue i ON i.issue_id = l.issue_id ORDER BY i.issue_id, l.pr_number";

    /// <summary>What the last read of the links came to.</summary>
    private const string Source = "SELECT state FROM jira_link_source";

    /// <summary>The sources of the evidence as the last derive saw them, in their order.</summary>
    private const string Sources = "SELECT source || ': ' || state FROM first_commit_source ORDER BY position";

    private const string SourcesNotAllRead = "- The sources of this evidence were not all read for this sprint";

    /// <summary>What the section says of how current Jira's links are (owner decision D137), where it is known that they were read.</summary>
    private const string LinksAsOfTheLastChange =
        "- Jira's development links are as of each issue's last change in Jira: they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. "
        + "A pull request linked to an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: one linked after the issue's sprint has closed can wait for it.\n";

    /// <summary>The whole line on a sprint's rows that do not rest on sources that were all read: every sentence of it has to be true when Jira's links are the one source not read.</summary>
    private const string SourcesNotAllReadWhole =
        "- The sources of this evidence were not all read for this sprint: the table under \"What was read\" says which, and why. "
        + "So a number here may be short of what the sources have, and \"not known\" stands where the store holds nothing: that is not a count of zero. "
        + "An issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n";

    /// <summary>What the report says under its table of what was read of a kind of Jira's links that is not held for an issue in the sprint's rows.</summary>
    private static string NotHeldForEveryIssue(string what) =>
        $"- {what} are not held for every issue: for an issue in the column's rows Jira did not give them when it was asked, or they were not asked for since the issue was fetched or last changed, or since the configured repositories or a host's address changed. "
        + (what == "The pull requests Jira lists"
            ? "Such an issue makes read in part the rows of the sprint it was delivered in, or the rows of the issues delivered between sprints, and no other sprint's.\n"
            : "Such an issue makes read in part the numbers that rest on the commits, and those only in the rows of the sprint it was delivered in, or in the rows of the issues delivered between sprints.\n");

    /// <summary>
    /// The evidence turned on, sprint 41, and <paramref name="count"/> issues delivered in it, FAKE-1 onwards.
    /// Each has one pull request, numbered 7400 and the issue's number, on a branch and under a title without
    /// any key, with one commit written on Tuesday the 6th at 10:00; Jira lists it for the issue.
    /// </summary>
    private static FakeGitHub AddIssuesEachWithALinkedPullRequest(PipelineHarness pipeline, int count)
    {
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in Enumerable.Range(1, count))
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        return github;
    }

    private static string SummaryRequest(PipelineHarness pipeline, string key) => $"GET rest/dev-status/latest/issue/summary?issueId={pipeline.Jira.IdOf(key)}";

    /// <summary>What is said of an issue of which the pull requests alone could not be read: its commits were (owner decision D142).</summary>
    private static string StoredWithoutPullRequests(string issueId, string because) =>
        $"Jira: the pull requests among the development links of issue {issueId} could not be read ({because}). It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n";

    private static string StoredWithoutLinks(string issueId, string because) =>
        $"Jira: the development links of issue {issueId} could not be read ({because}). It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n";

    [Test]
    public async Task When_the_endpoint_for_development_links_is_gone_the_read_stops_as_failed_and_everything_else_is_read_stored_and_reported()
    {
        // Five issues, each with a linked pull request. Jira answers every request for development links with 404.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithALinkedPullRequest(pipeline, 5);
        var gone = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => gone, StubHttpHandler.Json("""{"errorMessages":["Synthetic message naming Fake Person One"],"errors":{}}""", HttpStatusCode.NotFound));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The third issue in a row is the endpoint failing, not an issue: the read stops, and the command fails with its message.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutLinks(pipeline.Jira.IdOf("FAKE-1"), $"Jira answered 404 (NotFound) to {SummaryRequest(pipeline, "FAKE-1")}.")
            + StoredWithoutLinks(pipeline.Jira.IdOf("FAKE-2"), $"Jira answered 404 (NotFound) to {SummaryRequest(pipeline, "FAKE-2")}.")
            + $"Jira answered 404 (NotFound) to {SummaryRequest(pipeline, "FAKE-3")}. Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose development links could not be read, so the read was stopped. "
            + "The development links of 0 of 5 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.\n");
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3);

        // The failure is the source's state. Nothing else was lost to it: Jira's own data is stored, GitHub was read, and the run derived and reported.
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "failed" });
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: failed, outside 0", "FAKE-2: failed, outside 0", "FAKE-3: failed, outside 0" });
        await Assert.That((await pipeline.QueryAsync<(long, long, string)>("SELECT (SELECT COUNT(*) FROM issue), (SELECT COUNT(*) FROM pull_request), (SELECT state FROM pull_request_host)")).ToArray())
            .IsEquivalentTo(new[] { (5L, 5L, "read") });

        // Every pull request has its commits read, though no link names an issue for it (owner decision D122, as it stands from ticket 06 on).
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401, 7402, 7403, 7404, 7405 });

        // No link was read, so no pull request is any issue's; that is not known to be none, and the report says what it rests on.
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: failed read", "jira commit links: failed read" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, null, null, "partial") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| All issues | 5 | not known | not known | not known | not known | not known | not known |\n").And.Contains(SourcesNotAllRead);

        // No row rests on links that were read, so the section does not say how current the links are.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("as of each issue's last change");

        // The endpoint stays gone for three more syncs. An issue the store holds as failed is not counted
        // toward the three in a row, since its failing again says nothing new of the endpoint: so no read
        // stops any more. Every one of them is still a failed read of the source: issues were asked about,
        // and Jira gave the links of none. The command fails each time and says so. The issues are asked
        // about in the order they were last asked about, so the last one is the same at every sync: the
        // third, which the first sync stopped at.
        var first = pipeline.Jira.IdOf("FAKE-1");
        foreach (var sync in new[] { 2, 3, 4 })
        {
            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).EndsWith(
                StoredWithoutLinks(pipeline.Jira.IdOf("FAKE-3"), $"Jira answered 404 (NotFound) to {SummaryRequest(pipeline, "FAKE-3")}.")
                + "Jira was asked for the development links of 5 issues and gave none of them, so the read of them failed. "
                + "Each is stored without its links and is asked about again at the next sync. "
                + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.\n");
            await Assert.That(pipeline.Error.ToString()).DoesNotContain("so the read was stopped");
            await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "failed" });
            await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3 + (5 * (sync - 1)));
        }

        // The issues never asked about were asked about before those that had failed.
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(3).Take(3).ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-4"), pipeline.Jira.IdOf("FAKE-5"), first });
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: failed, outside 0", "FAKE-2: failed, outside 0", "FAKE-3: failed, outside 0", "FAKE-4: failed, outside 0", "FAKE-5: failed, outside 0" });
        await pipeline.RunAllAsync(["derive"]);
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: failed read", "jira commit links: failed read" });

        // The endpoint answers again. The next run asks about all five, and nothing is left unread.
        gone = false;
        pipeline.Error.GetStringBuilder().Clear();
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3 + (5 * 4));
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: read" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401, 7402, 7403, 7404, 7405 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 5, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).DoesNotContain("were not all read");

        // The links were read now, and the section says as of when they are: after the note on which pull requests are an issue's.
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("since none of them is chosen over another.\n" + LinksAsOfTheLastChange + "- A first commit time before the issue was created");
    }

    /// <summary>An answer of Jira's to one request for an issue's development links that the tool cannot take for the issue's links, with the request it answers and what the tool says of it.</summary>
    private static (string Path, Func<StubRequest, HttpResponseMessage> Answer, string Said) Unreadable(string how, string summaryRequest) => how switch
    {
        "a refusal" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal naming Fake Person One"],"errors":{}}""", HttpStatusCode.Forbidden),
            $"Jira answered 403 (Forbidden) to {summaryRequest}."),
        "an unknown shape" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json("""{"errors":[],"summary":"Synthetic text naming Fake Person One"}"""),
            "Jira's development summary answered in a shape this tool does not understand (InvalidOperationException)."),
        "errors of its own" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json("""{"errors":[{"message":"Synthetic error naming Fake Person One"}],"configErrors":[],"summary":{"pullrequest":{"overall":{"count":0},"byInstanceType":{}}}}"""),
            "Jira's development summary answered in a shape this tool does not understand (FormatException)."),
        "configuration errors of its own" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json("""{"errors":[],"configErrors":[{"message":"Synthetic error naming Fake Person One"}],"summary":{"pullrequest":{"overall":{"count":0},"byInstanceType":{}}}}"""),
            "Jira's development summary answered in a shape this tool does not understand (FormatException)."),
        "a tool it cannot be asked under" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json("""{"errors":[],"configErrors":[],"summary":{"pullrequest":{"overall":{"count":1},"byInstanceType":{"Synthetic tool naming Fake Person One":{"count":1,"name":"Fake"}}},"repository":{"overall":{"count":0},"byInstanceType":{}}}}"""),
            "Jira's development summary answered in a shape this tool does not understand (FormatException)."),
        "pull requests counted and no tool named" => (FakeJira.DevelopmentSummaryPath, StubHttpHandler.Json("""{"errors":[],"configErrors":[],"summary":{"pullrequest":{"overall":{"count":1},"byInstanceType":{}},"repository":{"overall":{"count":0},"byInstanceType":{}}}}"""),
            "Jira's development summary answered in a shape this tool does not understand (FormatException)."),
        "no pull request where the summary counted one" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errors":[],"detail":[]}"""),
            "Jira's development detail answered in a shape this tool does not understand (FormatException)."),
        "a pull request without an address" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json("""{"errors":[],"detail":[{"pullRequests":[{"id":"#7402","name":"Synthetic title naming Fake Person One"}]}]}"""),
            "Jira's development detail answered in a shape this tool does not understand (KeyNotFoundException)."),
        "an address in the configured repository that is no pull request's" => (FakeJira.DevelopmentDetailPath, StubHttpHandler.Json($$"""{"errors":[],"detail":[{"pullRequests":[{"url":"https://github.example.invalid/{{FakeGitHub.Repository}}/pull/74x2"}]}]}"""),
            "Jira's development detail answered in a shape this tool does not understand (FormatException)."),
        _ => throw new ArgumentOutOfRangeException(nameof(how)),
    };

    [Test]
    [Arguments("a refusal")]
    [Arguments("an address in the configured repository that is no pull request's")]
    [Arguments("an unknown shape")]
    [Arguments("errors of its own")]
    [Arguments("configuration errors of its own")]
    [Arguments("a tool it cannot be asked under")]
    [Arguments("pull requests counted and no tool named")]
    [Arguments("no pull request where the summary counted one")]
    [Arguments("a pull request without an address")]
    public async Task An_issue_whose_development_links_cannot_be_read_is_stored_without_them_is_never_taken_for_an_issue_without_links_and_the_others_are_read(string how)
    {
        // Three issues, each with a linked pull request. What Jira answers for the second is not its links.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithALinkedPullRequest(pipeline, 3);
        var second = pipeline.Jira.IdOf("FAKE-2");
        var (path, answer, said) = Unreadable(how, SummaryRequest(pipeline, "FAKE-2"));
        var unreadable = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, path, request => unreadable && request.Query["issueId"] == second, answer);

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // The read ends, and the console says what was not read, quoting nothing of the answer. An answer
        // that fails the summary as a whole takes the issue's commits with its pull requests, in one line;
        // one that is wrong only in what it says of pull requests costs those alone (owner decision D142).
        var pullRequestsAlone = how is "a tool it cannot be asked under" or "pull requests counted and no tool named" or "no pull request where the summary counted one"
            or "a pull request without an address" or "an address in the configured repository that is no pull request's";
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(pullRequestsAlone ? StoredWithoutPullRequests(second, said) : StoredWithoutLinks(second, said));
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0", "FAKE-2: failed, outside 0", "FAKE-3: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-3 -> 7403" });
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "read" });

        // The second issue has no pull request that is known, which is not none: the numbers say they do not rest on everything.
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray())
            .IsEquivalentTo(new[] { "github: read", "jira development links: partial", pullRequestsAlone ? "jira commit links: read" : "jira commit links: partial" });
        // GitHub was read whole: every pull request was collected, and what may be missing is a match.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 2, 2, "partial") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(SourcesNotAllReadWhole);

        // The table of what was read says which source it is, and of which kind: GitHub was read, and the
        // commits are held unless the answer that failed was the one both kinds share.
        await Assert.That(section).Contains(
            "| GitHub | read | read |\n"
            + "| Pull requests Jira lists | not held for every issue | held for every issue |\n"
            + $"| Commits Jira lists | {(pullRequestsAlone ? "held for every issue" : "not held for every issue")} | held for every issue |\n");
        await Assert.That(section).EndsWith(NotHeldForEveryIssue("The pull requests Jira lists") + (pullRequestsAlone ? "" : NotHeldForEveryIssue("The commits Jira lists")));

        // The next sync asks about that issue again, and about no other.
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { second });

        // Once they can be read they are, its pull request's commits with them, and the issue has its first commit time.
        unreadable = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-2 -> 7402", "FAKE-3 -> 7403" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401, 7403, 7402 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 3, 3, "complete") });
    }

    [Test]
    public async Task A_request_Jira_does_not_take_stops_the_read_at_once_keeps_what_was_read_and_the_next_run_asks_only_about_the_rest()
    {
        // Five issues. Jira answers the request for the third with 401: that is the client giving up, never one issue's failure.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithALinkedPullRequest(pipeline, 5);
        var third = pipeline.Jira.IdOf("FAKE-3");
        var refused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => refused && request.Query["issueId"] == third,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message naming Fake Person One"],"errors":{}}""", HttpStatusCode.Unauthorized));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira answered 401 (Unauthorized) to {SummaryRequest(pipeline, "FAKE-3")}. "
            + "The development links of 2 of 5 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed. "
            + $"The read stopped at issue {pipeline.Jira.IdOf("FAKE-3")}: it is stored without its linked pull requests and its linked commits. It is asked about again at the next sync.\n");

        // The two read before it are stored with their links, and the one the read stopped at as one whose
        // links could not be read. GitHub was still read: every pull request has its commits, and those of
        // the two are their issues'.
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0", "FAKE-2: read, outside 0", "FAKE-3: failed, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "failed" });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401, 7402, 7403, 7404, 7405 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 2, 2, "partial") });

        // Jira takes the request again. The next run asks about the three that are left, and about no other.
        refused = false;
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-4"), pipeline.Jira.IdOf("FAKE-5"), third });
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "read" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (5, 5, 5, "complete") });
    }

    [Test]
    public async Task A_sync_asks_only_about_an_issue_that_changed_since_its_links_were_read_and_a_backfill_asks_about_every_issue_again()
    {
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 3);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3);

        // Nothing changed: the next sync fetches the issues again, as every sync fetches the latest, and asks about none.
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3);

        // Jira no longer lists a pull request for the second issue or the third. The second issue changed since; the third did not.
        pipeline.Jira.Unlink("FAKE-2");
        pipeline.Jira.Unlink("FAKE-3");
        pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-2").Reestimated(Local(2026, 1, 20, 9), 5);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Only the issue that changed was asked about: its link is gone, and its pull request is no longer its.
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(3).ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-2") });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-3 -> 7403" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 2, 2, "complete") });

        // A backfill asks for everything again, the links of every issue too: the third issue's goes.
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3 + 1 + 3);
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 1, 1, "complete") });
    }

    [Test]
    public async Task Without_the_setting_nothing_is_asked_of_the_endpoint_and_nothing_of_a_link_is_stored()
    {
        // A pull request host and linked pull requests, and no firstCommitEvidence.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 2);
        pipeline.Config.Remove("firstCommitEvidence");

        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.Handler.Requests.Where(request => request.Path.Contains("dev-status", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(await pipeline.QueryAsync<long>("SELECT (SELECT COUNT(*) FROM jira_link_read) + (SELECT COUNT(*) FROM jira_pull_request_link) + (SELECT COUNT(*) FROM jira_link_source)")).IsEquivalentTo(new[] { 0L });
    }

    [Test]
    public async Task A_repository_added_to_the_configuration_has_every_issue_asked_about_again_and_a_link_into_it_is_no_longer_outside_what_is_read()
    {
        // Two issues. Jira lists for the first a pull request of a repository that is not configured.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        }

        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(9, "fake-org/fake-second"));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 1", "FAKE-2: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT reason FROM first_commit_issue ORDER BY issue_id")).ToArray()).IsEquivalentTo(new[] { "outside scope", "no match in readable scope" });

        // The repository is added. It has no pull request the list gives. No issue changed, and every issue is
        // asked about again all the same: what the store holds was matched against the old list.
        pipeline.Config["github"]!["repositories"] = new System.Text.Json.Nodes.JsonArray(FakeGitHub.Repository, "fake-org/fake-second");
        pipeline.Jira.Handler.On(HttpMethod.Get, "/api/v3/repos/fake-org/fake-second/pulls", StubHttpHandler.Json("[]"));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(2 + 2);
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0", "FAKE-2: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT i.issue_key || ' -> ' || l.repository || ' ' || l.pr_number FROM jira_pull_request_link l JOIN issue i ON i.issue_id = l.issue_id")).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1 -> fake-org/fake-second 9" });

        // The pull request is of a repository that is read now and is not in the store: the issue has a pull
        // request whose history is missing, where it had a link outside what is read.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT reason FROM first_commit_issue ORDER BY issue_id")).ToArray()).IsEquivalentTo(new[] { "missing history", "no match in readable scope" });

        // Taken out again, the stored link is to a repository that is not read: a derive alone says so, and the next sync stores it so.
        pipeline.Config["github"]!["repositories"] = new System.Text.Json.Nodes.JsonArray(FakeGitHub.Repository);
        await pipeline.RunAllAsync(["derive"]);
        await Assert.That((await pipeline.QueryAsync<string>("SELECT reason FROM first_commit_issue ORDER BY issue_id")).ToArray()).IsEquivalentTo(new[] { "outside scope", "no match in readable scope" });
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 1", "FAKE-2: read, outside 0" });
        await Assert.That(await pipeline.QueryAsync<string>(Links)).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<string>("SELECT reason FROM first_commit_issue ORDER BY issue_id")).ToArray()).IsEquivalentTo(new[] { "outside scope", "no match in readable scope" });
    }

    [Test]
    public async Task A_stored_pull_request_that_Jira_links_to_later_is_the_issues_with_the_commits_the_store_holds_and_keeps_them_when_it_is_written_again()
    {
        // One issue and one pull request without any key. At the first run Jira lists nothing for the issue:
        // the pull request is no issue's, and its commits are read all the same (owner decision D122, as it
        // stands from ticket 06 on).
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithALinkedPullRequest(pipeline, 1);
        pipeline.Jira.Unlink("FAKE-1");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 0, 0, "complete") });

        // Jira now lists the pull request, and the issue changed. The pull request itself did not: its list
        // entry is as stored, and the list is not what has its commits asked for.
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        pipeline.Jira.Issues.Single().Reestimated(Local(2026, 1, 20, 9), 5);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The pull request is the issue's from this run on, with the commits the store holds: nothing of it is asked for again.
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That(github.ReviewsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT commits FROM pull_request")).ToArray()).IsEquivalentTo(new[] { "read" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });

        // A review moves the pull request's last update, so its row is written again from its list entry:
        // with its commits, though no key was found for it.
        github.PullRequests.Single().Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 21, 12));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, long)>("SELECT commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("read", 1L) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });

        // The Ops team cannot be read at the next sync after another review, so the row is written without
        // its reviews being read; then the team is read and the row is written for its reviews alone. The
        // commits the store holds stay through both.
        github.PullRequests.Single().Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 22, 12));
        var rosterUnreadable = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, "/api/v3/orgs/fake-org/teams/fake-ops/members", _ => rosterUnreadable, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.NotFound));
        await pipeline.RunAllAsync(["sync"]);
        rosterUnreadable = false;
        var commitsAsked = github.CommitsAskedFor.Count;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(github.CommitsAskedFor.Count).IsEqualTo(commitsAsked);
        await Assert.That((await pipeline.QueryAsync<(string, string, long)>("SELECT history, commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("read", "read", 1L) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    public async Task A_connected_tool_that_the_summary_lists_with_no_pull_request_is_not_asked_and_the_issues_links_are_those_of_the_tool_that_has_one()
    {
        // The summary of the issue names two tools for pull requests: the connected GitHub with one, and another with none.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 1);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true, StubHttpHandler.Json(
            $$"""{"errors":[],"configErrors":[],"summary":{"pullrequest":{"overall":{"count":1},"byInstanceType":{"{{FakeJira.OtherInstanceType}}":{"count":0,"name":"Fake other"},"{{FakeJira.GitHubInstanceType}}":{"count":1,"name":"Fake GitHub"} } },"repository":{"overall":{"count":0},"byInstanceType":{} } } }"""));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.DevelopmentDetailsAskedFor).IsEquivalentTo(new[] { $"{pipeline.Jira.IdOf("FAKE-1")} {FakeJira.GitHubInstanceType} pullrequest" });
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401" });
    }

    [Test]
    public async Task Turned_off_a_link_the_store_still_holds_has_no_commit_asked_for()
    {
        // Filled with the setting on: the link, and the commits of the pull request it names.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithALinkedPullRequest(pipeline, 1);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        var askedOfTheEndpoint = pipeline.Jira.Handler.Requests.Count(request => request.Path.Contains("dev-status", StringComparison.Ordinal));

        // The setting is taken out, and the pull request gets a review, so the next sync writes its row again.
        pipeline.Config.Remove("firstCommitEvidence");
        github.PullRequests.Single().Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 21, 12));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The link stays in the store until a backfill (owner decision D128), and nothing reads it: no
        // commit is asked for, the row is written as a row without the setting is, and the endpoint is not asked.
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM jira_pull_request_link")).ToArray()).IsEquivalentTo(new[] { 7401L });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(string, long)>("SELECT commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("not read", 0L) });
        await Assert.That(pipeline.Jira.Handler.Requests.Count(request => request.Path.Contains("dev-status", StringComparison.Ordinal))).IsEqualTo(askedOfTheEndpoint);
    }

    [Test]
    public async Task The_links_of_an_issue_that_is_no_longer_in_the_store_go_with_it()
    {
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 2);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM jira_link_read), (SELECT COUNT(*) FROM jira_pull_request_link)")).ToArray()).IsEquivalentTo(new[] { (2L, 2L) });

        // The second issue is deleted in Jira. A backfill removes it from the store, and what was read of its links with it.
        pipeline.Jira.Delete(pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-2"));
        await pipeline.RunAllAsync(["backfill"]);

        await Assert.That((await pipeline.QueryAsync<(long, long)>("SELECT (SELECT COUNT(*) FROM jira_link_read), (SELECT COUNT(*) FROM jira_pull_request_link)")).ToArray()).IsEquivalentTo(new[] { (1L, 1L) });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401" });
    }

    [Test]
    public async Task A_read_under_a_changed_list_of_repositories_that_stops_keeps_nothing_matched_against_the_old_list_and_the_next_read_asks_only_about_the_rest()
    {
        // Three issues with linked pull requests, read under the one configured repository.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 3);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count).IsEqualTo(3);

        // A repository is added, so every issue is asked about again. Jira does not take the request for the second.
        pipeline.Config["github"]!["repositories"] = new System.Text.Json.Nodes.JsonArray(FakeGitHub.Repository, "fake-org/fake-second");
        pipeline.Jira.Handler.On(HttpMethod.Get, "/api/v3/repos/fake-org/fake-second/pulls", StubHttpHandler.Json("[]"));
        var second = pipeline.Jira.IdOf("FAKE-2");
        var refused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => refused && request.Query["issueId"] == second,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));

        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);

        // What the store held of the second and the third issue was matched against the old list, and is gone
        // with it: the second is the issue the read stopped at, and the third has no row.
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0", "FAKE-2: failed, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401" });
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "failed" });

        // The next read is under the list the store's links are now of: it asks about the two that are left.
        refused = false;
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-3"), second });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-2 -> 7402", "FAKE-3 -> 7403" });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (3, 3, 3, "complete") });
    }

    [Test]
    public async Task When_Jiras_links_and_a_pull_request_host_both_cannot_be_read_the_command_says_what_each_said()
    {
        // Jira does not take the first request for development links, and GitHub refuses its list of pull requests.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 2);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true, StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.NotFound));

        var exit = await pipeline.RunAsync("sync");

        // GitHub was still asked after the links failed, and both failures are said, the links' first.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira answered 401 (Unauthorized) to {SummaryRequest(pipeline, "FAKE-1")}. "
            + "The development links of 0 of 2 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed. "
            + $"The read stopped at issue {pipeline.Jira.IdOf("FAKE-1")}: it is stored without its linked pull requests and its linked commits. It is asked about again at the next sync.\n"
            + "GitHub answered 404 (NotFound) to GET repos/fake-org/fake-sample/pulls?state=all&sort=updated&direction=desc&per_page=100.\n");
        await Assert.That((await pipeline.QueryAsync<(string, string)>("SELECT (SELECT state FROM jira_link_source), (SELECT state FROM pull_request_host)")).ToArray()).IsEquivalentTo(new[] { ("failed", "failed") });
    }

    [Test]
    public async Task A_linked_pull_request_that_is_not_collected_keeps_a_later_one_from_giving_the_issues_first_commit_time()
    {
        // GitHub's pull requests are collected from Saturday 3 January; sprint 41 begins on Monday the 5th,
        // so its rows rest on a full read. Jira lists two pull requests for the issue. The first attempt was
        // opened and closed in December and is not collected; the second was opened on Tuesday the 6th.
        await using var pipeline = new PipelineHarness();
        var github = AddIssuesEachWithALinkedPullRequest(pipeline, 1);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-03";
        github.AddPullRequest(7399, Accounts.AuthorOne, Local(2025, 12, 29, 12)).Commit(Sha(99), authored: Local(2025, 12, 29, 10)).Closed(Local(2025, 12, 30, 12));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7399));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The store holds both links and one pull request. Which attempt was the first is not known, so the
        // issue has no first commit time and no offset: the later attempt shows work observed by its date.
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7399", "FAKE-1 -> 7401" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM pull_request")).ToArray()).IsEquivalentTo(new[] { 7401L });
        await Assert.That((await pipeline.QueryAsync<(long, string?, string, string?, double?, long)>(
            "SELECT attributed_pr_count, first_commit, reason, work_observed_by, offset_days, (SELECT COUNT(*) FROM first_commit_pr WHERE selected = 1) FROM first_commit_issue")).ToArray())
            .IsEquivalentTo(new (long, string?, string, string?, double?, long)[] { (1, null, "missing history", "2026-01-06T16:00:00.000Z", null, 0) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, string)>(
            "SELECT issue_count, attributed_issue_count, first_commit_issue_count, work_observed_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'")).ToArray())
            .IsEquivalentTo(new (long, long?, long?, long?, string)[] { (1, 1, 0, 1, "complete") });
    }

    [Test]
    public async Task One_issue_at_which_the_client_gives_up_every_time_does_not_keep_the_issues_after_it_unread()
    {
        // Four issues. Jira does not take the request for the second, at this sync and at the next.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 4);
        var second = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == second,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));

        // The first sync stops at once at the second issue, as a client that gave up always stops a read.
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-1"), second });
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0", "FAKE-2: failed, outside 0" });

        // The second sync asks about the issues never asked about first, and about the one that stopped the
        // last read after them. It stops there again and fails again, and by then the others are read.
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);

        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(2).ToArray()).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-3"), pipeline.Jira.IdOf("FAKE-4"), second });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira answered 401 (Unauthorized) to {SummaryRequest(pipeline, "FAKE-2")}. "
            + "The development links of 2 of 3 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed. "
            + $"The read stopped at issue {pipeline.Jira.IdOf("FAKE-2")}: it is stored without its linked pull requests and its linked commits. It is asked about again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: read, outside 0", "FAKE-2: failed, outside 0", "FAKE-3: read, outside 0", "FAKE-4: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-3 -> 7403", "FAKE-4 -> 7404" });
    }

    [Test]
    public async Task An_issue_whose_links_could_not_be_read_once_gets_its_turn_again_though_an_issue_before_it_stops_every_read()
    {
        // Four issues. Jira does not take the request for the first, at any sync: the client gives up there
        // and the read stops. At the second sync it refuses the third as well, once.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 4);
        var (first, third) = (pipeline.Jira.IdOf("FAKE-1"), pipeline.Jira.IdOf("FAKE-3"));
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == first,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: failed, outside 0" });

        // The second sync asks about the three never asked about, of which the third is refused, and then
        // about the first, where it stops. The console says of the third that it is asked for again at the next sync.
        var thirdRefused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => thirdRefused && request.Query["issueId"] == third,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            StoredWithoutLinks(pipeline.Jira.IdOf("FAKE-3"), $"Jira answered 403 (Forbidden) to {SummaryRequest(pipeline, "FAKE-3")}.")
            + $"Jira answered 401 (Unauthorized) to {SummaryRequest(pipeline, "FAKE-1")}. "
            + "The development links of 2 of 4 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed. "
            + $"The read stopped at issue {pipeline.Jira.IdOf("FAKE-1")}: it is stored without its linked pull requests and its linked commits. It is asked about again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: failed, outside 0", "FAKE-2: read, outside 0", "FAKE-3: failed, outside 0", "FAKE-4: read, outside 0" });

        // The third sync has two issues left, both stored as failed. The one asked about longest ago comes
        // first: the third, whose links Jira now gives. Only then the first, which stops the read again. In
        // the order the store lists them the first would come first, and the third would never be asked about.
        thirdRefused = false;
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);

        await Assert.That(string.Join(", then ", pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked))).IsEqualTo($"{third}, then {first}");
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: failed, outside 0", "FAKE-2: read, outside 0", "FAKE-3: read, outside 0", "FAKE-4: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-2 -> 7402", "FAKE-3 -> 7403", "FAKE-4 -> 7404" });

        // The fourth sync asks about the first alone.
        asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { first });
    }

    [Test]
    public async Task A_sync_in_which_an_issues_links_only_fail_again_as_before_changes_nothing_a_figure_rests_on_and_asks_for_no_derive()
    {
        // Two issues. Jira refuses the links of the second at every sync.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 2);
        var second = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == second,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var report = await pipeline.ReadReportAsync(41);

        // The next sync asks about the second again and is refused again. The store notes that it was asked
        // about, to order the next read, and that is no change to the data: a report is written without a derive.
        await pipeline.RunAllAsync(["sync"], ["report", "--sprint", "41"]);

        // The first sync asked about the first issue and then the second: the first and the second read
        // there ever was. The second sync asked about the second alone, which is the third read.
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Count(id => id == second)).IsEqualTo(2);
        await Assert.That(string.Join(", ", await pipeline.QueryAsync<string>("SELECT i.issue_key || ' at read ' || r.attempt FROM jira_link_read r JOIN issue i ON i.issue_id = r.issue_id ORDER BY i.issue_id")))
            .IsEqualTo("FAKE-1 at read 1, FAKE-2 at read 3");
        await Assert.That(await pipeline.ReadReportAsync(41)).IsEqualTo(report);
    }

    [Test]
    [Arguments("not delivered")]
    [Arguments("of a type left out")]
    public async Task An_issue_that_is_in_no_row_and_whose_links_cannot_be_read_makes_no_row_read_in_part(string theOther)
    {
        // Owner decision D138. GitHub is read whole and has no start date. FAKE-1 is delivered between the
        // sprints and has a linked pull request. FAKE-2's links are refused, and FAKE-2 is in no row: it is
        // not delivered, or it is delivered in sprint 41 and of a type the setting leaves out. An issue
        // makes read in part the rows of the sprint it was delivered in, and this one is in none.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        var github = FakeGitHub.For(pipeline);
        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-1");
        github.AddPullRequest(7401, Accounts.AuthorOne, Local(2026, 1, 16, 10)).Commit(Sha(1), authored: Local(2026, 1, 15, 12));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(7401));
        var other = pipeline.Jira.AddIssue("FAKE-2", Local(2026, 1, 6, 9));
        if (theOther == "of a type left out")
        {
            TurnOn(pipeline, FakeIssueType.Spike.Id);
            other.OfType(FakeIssueType.Spike).AssignedTo(People.Two).InSprints(41).Moved(Local(2026, 1, 7, 9), Workflow.Development).Moved(Local(2026, 1, 9, 9), Workflow.Done);
        }
        else
        {
            TurnOn(pipeline);
        }

        var second = other.Id;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == second,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Over the whole store both kinds are read in part, and the issue is asked about again at every
        // sync. No row has it: every row rests on a full read, every count is a count, and the report says
        // of each kind that it is held for every issue in its rows.
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "github: read", "jira development links: partial", "jira commit links: partial" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT COALESCE(sprint_id, 'none') || ': ' || coverage || ', ' || commit_link_coverage FROM first_commit_evidence_per_sprint WHERE population = 'delivered' ORDER BY sprint_id IS NULL, sprint_id")).ToArray())
            .IsEquivalentTo(new[] { "41: complete, complete", "42: complete, complete", "none: complete, complete" });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains(BetweenSprintsTableHead + (theOther == "of a type left out" ? "| All issues but the types left out" : "| All issues") + " | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n");
        await Assert.That(section).DoesNotContain("were not all read").And.DoesNotContain("not known", StringComparison.OrdinalIgnoreCase).And.DoesNotContain("not held for every issue");
        await Assert.That(section).Contains("| Pull requests Jira lists | held for every issue | held for every issue |\n| Commits Jira lists | held for every issue | held for every issue |\n");
    }

    [Test]
    public async Task On_Azure_DevOps_a_pull_request_that_only_a_link_of_Jiras_names_has_its_commits_read_and_keeps_them_when_its_row_is_written_again()
    {
        // The defining case's issue, and Azure DevOps alone. Its one pull request has no key in its branch or
        // its title; Jira lists it for the issue, from another connected tool than GitHub's. Its threads are
        // refused at the first run.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssueWithoutAHost(pipeline);
        var ado = FakeAdo.For(pipeline);
        ado.AddPullRequest(7401, AdoIdentities.AuthorOne, Local(2026, 1, 6, 10)).Commit(Sha(1), authored: Local(2026, 1, 5, 12)).Completed(Local(2026, 1, 8, 17));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeAdo.PullRequestWebUrl(7401), "fake-azure-devops.synthetic");
        var threadsRefused = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeAdo.ThreadsPath(7401), _ => threadsRefused, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.NotFound));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The link names the pull request as the store names it, and that is enough for its commits to be
        // asked for (owner decision D122): the issue has its first commit time, 72 hours before its first work-status entry.
        await Assert.That((await pipeline.QueryAsync<(string, string, long)>("SELECT host, repository, pr_number FROM jira_pull_request_link")).ToArray()).IsEquivalentTo(new[] { ("ado", FakeAdo.RepositoryKey, 7401L) });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_issue_key")).IsEquivalentTo(new[] { 0L });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(string, string, long)>("SELECT history, commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("failed", "read", 1L) });
        await Assert.That((await pipeline.QueryAsync<(string, double, long)>("SELECT e.first_commit, e.offset_days * 24, p.jira_link FROM first_commit_issue e JOIN first_commit_pr p ON p.issue_id = e.issue_id")).ToArray())
            .IsEquivalentTo(new[] { ("2026-01-05T18:00:00.000Z", -72d, 1L) });

        // The threads can be read at the next run, so the row is written again for them. The pull request
        // is closed as stored, so its commits are not asked for again, and the ones the store holds stay.
        threadsRefused = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(string, string, long)>("SELECT history, commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("read", "read", 1L) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    [Arguments("https://fake-ado-org@ado.example.invalid/fake-ado-org/Fake%20Project/_git/fake-ado-sample/pullrequest/7401")]
    [Arguments("https://ado.example.invalid/fake-ado-org/Fake%20Project/_Git/fake-ado-sample/PullRequest/7401")]
    [Arguments("http://ado.example.invalid/fake-ado-org/Fake%20Project/_git/fake-ado-sample/pullrequest/7401")]
    public async Task On_Azure_DevOps_a_link_in_another_valid_form_of_a_configured_repositorys_address_is_that_pull_request(string address)
    {
        // The defining case's issue, and Azure DevOps alone. Jira lists the issue's one pull request, which no
        // key names, in another form than the fake's own (FakeAdo.PullRequestWebUrl): with the user name
        // Azure DevOps writes before the server, with steps in another case, or under the other scheme.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssueWithoutAHost(pipeline);
        var ado = FakeAdo.For(pipeline);
        ado.AddPullRequest(7401, AdoIdentities.AuthorOne, Local(2026, 1, 6, 10)).Commit(Sha(1), authored: Local(2026, 1, 5, 12)).Completed(Local(2026, 1, 8, 17));
        pipeline.Jira.LinkPullRequest("FAKE-1", address, "fake-azure-devops.synthetic");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // It is the configured repository's pull request, and never one outside the configured repositories.
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: read, outside 0" });
        await Assert.That((await pipeline.QueryAsync<(string, string, long)>("SELECT host, repository, pr_number FROM jira_pull_request_link")).ToArray()).IsEquivalentTo(new[] { ("ado", FakeAdo.RepositoryKey, 7401L) });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, 1, 1, "complete") });
    }

    [Test]
    [Arguments("https://ado.example.invalid/fake-ado-org/_git/fake-ado-sample/pullrequest/7401")]
    [Arguments("https://ado.example.invalid/fake-ado-org/Fake%20Project/_workitems/edit/7401")]
    [Arguments("https://github.example.invalid/fake-org/fake-unapproved/pull/7401/files")]
    public async Task A_link_on_a_configured_server_that_the_tool_cannot_read_as_any_repositorys_pull_request_fails_the_read_of_its_issue_and_says_so(string address)
    {
        // Both hosts. Jira lists for the issue an address on a configured server that is no pull request's in
        // a form the tool reads: it could be a configured repository's pull request in a form the tool does not
        // know, so it is never taken for a pull request outside the configured repositories.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssueWithoutAHost(pipeline);
        FakeGitHub.For(pipeline);
        var ado = FakeAdo.For(pipeline);
        ado.AddPullRequest(7401, AdoIdentities.AuthorOne, Local(2026, 1, 6, 10)).Commit(Sha(1), authored: Local(2026, 1, 5, 12)).Completed(Local(2026, 1, 8, 17));
        pipeline.Jira.LinkPullRequest("FAKE-1", address, "fake-azure-devops.synthetic");

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // One issue is that issue's failure, not the source's (owner decision D140): the command succeeds and
        // says so, the issue is stored without its links, and its sprint's rows are read in part.
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString()).Contains(
            $"Jira: the pull requests among the development links of issue {pipeline.Jira.IdOf("FAKE-1")} could not be read (Jira's development detail answered in a shape this tool does not understand (FormatException).). "
            + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.");
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: failed, outside 0" });
        await Assert.That(await pipeline.QueryAsync<string>(Links)).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, string)[] { (1, null, null, "partial") });
        await Assert.That((await pipeline.QueryAsync<long?>("SELECT outside_scope_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'")).ToArray()).IsEquivalentTo(new long?[] { null });
    }

    [Test]
    public async Task On_Azure_DevOps_turned_off_a_link_the_store_still_holds_has_no_commit_asked_for()
    {
        // Filled with the setting on, Azure DevOps alone: an open pull request without any key that Jira
        // lists for the issue, and its commits. An open pull request's commits are asked for at every sync
        // while the setting is on (owner decision D135).
        await using var pipeline = new PipelineHarness();
        AddDefiningIssueWithoutAHost(pipeline);
        var ado = FakeAdo.For(pipeline);
        ado.AddPullRequest(7401, AdoIdentities.AuthorOne, Local(2026, 1, 6, 10)).Commit(Sha(1), authored: Local(2026, 1, 5, 12));
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeAdo.PullRequestWebUrl(7401), "fake-azure-devops.synthetic");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That((await pipeline.QueryAsync<(string, long)>("SELECT commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("read", 1L) });
        var askedOfTheEndpoint = pipeline.Jira.Handler.Requests.Count(request => request.Path.Contains("dev-status", StringComparison.Ordinal));

        // The setting is taken out. The next sync reads the list and the open pull request's threads, as any sync does.
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The link stays in the store until a backfill (owner decision D128), and nothing reads it: no
        // commit is asked for, the row is written as a row without the setting is, and the endpoint is not asked.
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM jira_pull_request_link")).ToArray()).IsEquivalentTo(new[] { 7401L });
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 7401 });
        await Assert.That(ado.ThreadsAskedFor).IsEquivalentTo(new[] { 7401, 7401 });
        await Assert.That((await pipeline.QueryAsync<(string, long)>("SELECT commits, (SELECT COUNT(*) FROM pull_request_commit) FROM pull_request")).ToArray()).IsEquivalentTo(new[] { ("not read", 0L) });
        await Assert.That(pipeline.Jira.Handler.Requests.Count(request => request.Path.Contains("dev-status", StringComparison.Ordinal))).IsEqualTo(askedOfTheEndpoint);
    }

    [Test]
    [Arguments(1)]
    [Arguments(2)]
    public async Task A_dropped_connection_on_a_request_for_the_links_is_waited_out_once_Jira_has_answered_a_request_of_the_same_command(int request)
    {
        // Jira's own fetch is answered, and then the connection drops once, on the first or the second request
        // for an issue's development summary. The links are read through the client of Jira's own data in the
        // same command, which has seen Jira answer (owner decision D111), so the failure is waited out and the
        // request sent again, on the first request for the links as on any later one.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 3);
        var asked = 0;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => ++asked == request,
            _ => throw new HttpRequestException(HttpRequestError.ConnectionError, "synthetic: the connection dropped"));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n"))
            .IsEqualTo($"The connection to Jira failed. Waiting 5 seconds before asking again ({SummaryRequest(pipeline, $"FAKE-{request}")}).\n");
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "read" });
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-2 -> 7402", "FAKE-3 -> 7403" });
    }

    [Test]
    public async Task Jiras_own_fetch_and_the_read_of_its_links_spend_one_budget_on_failures_in_a_command()
    {
        // Jira's own fetch waits out three answers of 503 that each ask for 299 seconds: nearly the 15 minutes
        // a command spends on failures on one host. Then the first request for the links is answered 503 and
        // asks for 5 seconds more.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 3);
        pipeline.Jira.Handler.AnswerNext(HttpMethod.Get, "/rest/api/3/status", Unavailable(299), Unavailable(299), Unavailable(299));
        pipeline.Jira.Handler.AnswerNext(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, Unavailable(5));

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        // Jira is one host to the budget, whichever of its reads fails: the wait would take the command past
        // it, so the read of the links ends there and the command fails, after the report was written.
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString()).Contains(
            $"Jira answered 503 (ServiceUnavailable) to {SummaryRequest(pipeline, "FAKE-1")}, and waiting again would bring the time this command has spent on failed requests and on waits to more than 15 minutes. Run the command again later.");
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "failed" });
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor).IsEquivalentTo(new[] { pipeline.Jira.IdOf("FAKE-1") });

        static Func<StubRequest, HttpResponseMessage> Unavailable(int seconds) => _ =>
        {
            var response = new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
            return response;
        };
    }

    /// <summary>
    /// Sprint 41 and six issues delivered in it, none with a pull request. Jira lists a commit for each of
    /// <paramref name="withCommits"/>, which no history holds, and nothing for the others; and it answers
    /// every detail of the commits in a shape the tool does not read.
    /// </summary>
    private static void AddIssuesOfWhichSomeHaveCommitsJiraAnswersInAnotherShape(PipelineHarness pipeline, params int[] withCommits)
    {
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        FakeGitHub.For(pipeline);
        foreach (var number in Enumerable.Range(1, 6))
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        }

        foreach (var number in withCommits)
        {
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(90 + number));
        }

        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["dataType"] == "repository",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"repositories":"Synthetic text of another shape"}]}"""));
    }

    [Test]
    public async Task While_Jira_answers_the_commits_in_another_shape_every_sync_that_asks_for_three_issues_commits_fails_whatever_other_issues_were_answered()
    {
        // Owner decision D153, the final review's finding 5. Jira lists commits for FAKE-1, FAKE-3 and FAKE-5
        // and nothing for the three between them: those are neither asked nor answered for their commits.
        await using var pipeline = new PipelineHarness();
        AddIssuesOfWhichSomeHaveCommitsJiraAnswersInAnotherShape(pipeline, 1, 3, 5);
        const string CommitsSource = "SELECT commits FROM jira_link_source";

        // Sync 1 asks about all six; sync 2 asks again about the three; before sync 3 an issue without
        // commits changes in Jira, and before the last run another: each is asked about and answered with
        // nothing, which says nothing of whether the commits can be read.
        var exits = new List<int>();
        foreach (var (step, changed) in new[] { (1, (string?)null), (2, null), (3, "FAKE-2"), (4, null), (5, "FAKE-4") })
        {
            if (changed is not null)
            {
                pipeline.Jira.Issues.Single(issue => issue.Key == changed).Reestimated(Local(2026, 1, 20 + step, 9), 3);
            }

            pipeline.Error.GetStringBuilder().Clear();
            exits.Add(step < 4 ? await pipeline.RunAsync("sync") : await pipeline.RunAsync("run", "--sprint", "41"));
            await Assert.That((await pipeline.QueryAsync<string>(CommitsSource)).ToArray()).IsEquivalentTo(new[] { "failed" });
            await Assert.That(pipeline.Error.ToString()).Contains(
                "Jira was asked for the linked commits of 3 issues and gave none of them, so the read of them failed. Each is stored without them and is asked about again at the next sync.");
        }

        // At every sync the command ends with an error (owner decision D145), and the pull request links are read.
        await Assert.That(exits).IsEquivalentTo(new[] { 1, 1, 1, 1, 1 });
        await Assert.That((await pipeline.QueryAsync<string>(Source)).ToArray()).IsEquivalentTo(new[] { "read" });
    }

    [Test]
    public async Task While_Jira_answers_the_commits_of_two_issues_in_another_shape_every_sync_ends_and_their_sprints_rows_are_read_in_part()
    {
        // Owner decisions D140 and D153: one or two such issues are those issues' failure, not the source's.
        await using var pipeline = new PipelineHarness();
        AddIssuesOfWhichSomeHaveCommitsJiraAnswersInAnotherShape(pipeline, 1, 3);

        foreach (var step in new[] { 1, 2, 3 })
        {
            await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);
            await Assert.That((await pipeline.QueryAsync<string>("SELECT commits FROM jira_link_source")).ToArray()).IsEquivalentTo(new[] { "read" });
            await Assert.That((await pipeline.QueryAsync<string>("SELECT coverage || ', ' || commit_link_coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'")).ToArray())
                .IsEquivalentTo(new[] { "complete, partial" });
        }
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_the_client_gives_up_at_an_issue_what_the_store_held_of_it_is_kept_only_while_the_issue_has_not_changed_since(bool changedSince)
    {
        // Owner decision D154, the final review's finding 8. FAKE-1 and FAKE-2 have cycles that start with a
        // brief visit, and each has one pull request, which no key names: Jira lists it for the issue, and it
        // gives the issue its first commit time, 23 hours before its first entry into a work status. Read whole.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssueWithoutAHost(pipeline);
        var github = FakeGitHub.For(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 8, 13), delivered: DefiningDelivery);
        foreach (var number in new[] { 1, 2 })
        {
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 8, 9)).Commit(Sha(number), authored: Local(2026, 1, 7, 12 + number));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        const string Evidence = "SELECT i.issue_key || ': ' || e.attributed_pr_count || ', ' || COALESCE(e.first_commit, 'no time') || ', ' || COALESCE(CAST(ROUND(e.offset_days * 24) AS INTEGER), 'no offset') FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_id";
        const string Pairs = "SELECT coverage || ', pairs ' || pair_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'brief start'";
        await Assert.That((await pipeline.QueryAsync<string>(Evidence)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1, 2026-01-07T19:00:00.000Z, -23", "FAKE-2: 1, 2026-01-07T20:00:00.000Z, -23" });

        // FAKE-2 changes in Jira, or does not. A backfill asks about both issues again, and the client gives
        // up at FAKE-2: Jira answers its summary 503 at every try.
        if (changedSince)
        {
            pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-2").Reestimated(Local(2026, 1, 20, 9), 3);
        }

        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        var givingUp = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => givingUp && request.Query["issueId"] == fake2,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic outage"],"errors":{}}""", HttpStatusCode.ServiceUnavailable));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // Unchanged, FAKE-2 keeps its link, its first commit time and its pair, and its sprint's rows rest on
        // its links as before. Changed since, it loses them, and its sprint's rows are read in part.
        await Assert.That((await pipeline.QueryAsync<long>($"SELECT COUNT(*) FROM jira_pull_request_link WHERE issue_id = '{fake2}'")).ToArray()).IsEquivalentTo(new[] { changedSince ? 0L : 1L });
        await Assert.That((await pipeline.QueryAsync<string>(Evidence)).ToArray()).IsEquivalentTo(changedSince
            ? new[] { "FAKE-1: 1, 2026-01-07T19:00:00.000Z, -23", "FAKE-2: 0, no time, no offset" }
            : new[] { "FAKE-1: 1, 2026-01-07T19:00:00.000Z, -23", "FAKE-2: 1, 2026-01-07T20:00:00.000Z, -23" });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { changedSince ? "partial, pairs 1" : "complete, pairs 2" });

        // The console names the issue the read stopped at and says what became of what the store held of it.
        await Assert.That(pipeline.Error.ToString()).Contains(changedSince
            ? $"The read stopped at issue {fake2}: the linked pull requests the store held of it are removed, since the issue changed in Jira since they were read; it is stored without its linked commits. It is asked about again at the next sync."
            : $"The read stopped at issue {fake2}: the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read; that Jira listed no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.");

        // Either way FAKE-2 is asked about again at the next read, which reads it whole.
        givingUp = false;
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { fake2 });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { "complete, pairs 2" });
    }

    [Test]
    public async Task An_issue_whose_links_a_read_kept_when_the_client_gave_up_there_is_asked_about_after_the_others_at_the_next_read()
    {
        // Owner decision D154, and the order that keeps an issue that stops every read from starving the
        // others. Three issues, read whole. At a backfill the client gives up at FAKE-1, which has not
        // changed: its links are kept, and FAKE-2 and FAKE-3 are not asked about.
        await using var pipeline = new PipelineHarness();
        AddIssuesEachWithALinkedPullRequest(pipeline, 3);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var first = pipeline.Jira.IdOf("FAKE-1");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == first,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await Assert.That((await pipeline.QueryAsync<string>(LinkReads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: kept, outside 0", "FAKE-2: read before backfill, outside 0", "FAKE-3: read before backfill, outside 0" });

        // The next sync asks about the two the backfill did not come to first, and about FAKE-1 last, where
        // the client gives up again. In the store's own order FAKE-1 would stop the read before either.
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(string.Join(", then ", pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked)))
            .IsEqualTo($"{pipeline.Jira.IdOf("FAKE-2")}, then {pipeline.Jira.IdOf("FAKE-3")}, then {first}");
        await Assert.That((await pipeline.QueryAsync<string>(Links)).ToArray()).IsEquivalentTo(new[] { "FAKE-1 -> 7401", "FAKE-2 -> 7402", "FAKE-3 -> 7403" });
    }
}
