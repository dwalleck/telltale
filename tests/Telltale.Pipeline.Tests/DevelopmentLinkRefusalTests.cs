using System.Net;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// What a read of Jira's development links keeps of an issue whose answer Jira refuses, or gives in a shape the
/// tool does not read (owner decision D156, follow-up ticket 09), beside what it keeps when the client gives up
/// at the issue (D154): what the store held of each kind is kept while the issue has not changed in Jira since
/// it was read, and removed otherwise. The synthetic hosts are <see cref="FakeJira"/> and
/// <see cref="FakeGitHub"/>; sprint 41 runs from Monday 5 January to Monday 19 January 2026.
/// </summary>
public class DevelopmentLinkRefusalTests
{
    /// <summary>Each delivered issue: its attributed pull requests, its first commit time and its offset in whole hours.</summary>
    private const string Evidence =
        "SELECT i.issue_key || ': ' || e.attributed_pr_count || ', ' || COALESCE(e.first_commit, 'no time') || ', ' || COALESCE(CAST(ROUND(e.offset_days * 24) AS INTEGER), 'no offset') FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_id";

    /// <summary>What sprint 41's brief starts rest on, and how many pairs they have.</summary>
    private const string Pairs = "SELECT coverage || ', pairs ' || pair_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'brief start'";

    /// <summary>What the store holds of each issue's two reads: its pull request links, and its commits.</summary>
    private const string Reads =
        """
        SELECT i.issue_key || ': pull requests ' || COALESCE((SELECT r.state FROM jira_link_read r WHERE r.issue_id = i.issue_id), 'never asked')
               || ', commits ' || COALESCE((SELECT c.state FROM jira_commit_read c WHERE c.issue_id = i.issue_id), 'never asked')
        FROM issue i ORDER BY i.issue_id
        """;

    /// <summary>Each delivered issue: the commits Jira lists for it, the pull requests that hold one, and what the search came to.</summary>
    private const string Candidates =
        "SELECT i.issue_key || ': ' || e.linked_commit_count || ' linked, ' || e.candidate_pr_count || ' candidates, ' || COALESCE(e.candidate_lookup, 'no lookup') FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_id";

    /// <summary>What the two kinds of numbers of sprint 41's delivered issues rest on: the first two tables' (the hosts and Jira's pull request links), and the commits Jira lists.</summary>
    private const string Coverages =
        "SELECT 'evidence ' || coverage || ', commits ' || commit_link_coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    private static string SummaryRequest(string issueId) => $"GET rest/dev-status/latest/issue/summary?issueId={issueId}";

    /// <summary>
    /// The example of ticket 09, on synthetic data: FAKE-1 and FAKE-2 are delivered in sprint 41 and their cycles
    /// start with a brief visit. Each has one pull request, which no key names: Jira lists it for the issue, and
    /// it gives the issue its first commit time, 23 hours before its first entry into a work status. Jira lists
    /// no commit for either, unless a test adds one. Gives the synthetic GitHub.
    /// </summary>
    private static FakeGitHub AddTwoIssuesWhoseOnlyRouteIsAJiraLink(PipelineHarness pipeline)
    {
        AddDefiningIssueWithoutAHost(pipeline);
        var github = FakeGitHub.For(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 8, 13), delivered: DefiningDelivery);
        foreach (var number in new[] { 1, 2 })
        {
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 8, 9)).Commit(Sha(number), authored: Local(2026, 1, 7, 12 + number));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        return github;
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_Jira_refuses_an_issues_summary_what_the_store_held_of_it_is_kept_only_while_the_issue_has_not_changed_since(bool changedSince)
    {
        // Owner decision D156. Both issues have their pull request, their first commit time and their pair.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { "complete, pairs 2" });

        // FAKE-2 changes in Jira, or does not. A backfill asks about both issues again, and Jira refuses
        // FAKE-2's summary: one request for both kinds, so both fail. One issue is not the endpoint failing,
        // and the backfill succeeds.
        if (changedSince)
        {
            pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-2").Reestimated(Local(2026, 1, 20, 9), 3);
        }

        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        var refusing = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => refusing && request.Query["issueId"] == fake2,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(0);
        await pipeline.RunAllAsync(["derive"]);

        // Unchanged, FAKE-2 keeps its link, its first commit time and its pair, and its sprint's rows rest on
        // its links as before. Changed since, it loses them, and its sprint's rows are read in part.
        await Assert.That((await pipeline.QueryAsync<long>($"SELECT COUNT(*) FROM jira_pull_request_link WHERE issue_id = '{fake2}'")).ToArray()).IsEquivalentTo(new[] { changedSince ? 0L : 1L });
        await Assert.That((await pipeline.QueryAsync<string>(Evidence)).ToArray()).IsEquivalentTo(changedSince
            ? new[] { "FAKE-1: 1, 2026-01-07T19:00:00.000Z, -23", "FAKE-2: 0, no time, no offset" }
            : new[] { "FAKE-1: 1, 2026-01-07T19:00:00.000Z, -23", "FAKE-2: 1, 2026-01-07T20:00:00.000Z, -23" });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { changedSince ? "partial, pairs 1" : "complete, pairs 2" });

        // The console names the issue whose answer failed and says what became of each kind the store held of it.
        var refused = $"Jira answered 403 (Forbidden) to {SummaryRequest(fake2)}.";
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(changedSince
            ? $"Jira: the development links of issue {fake2} could not be read ({refused}): the linked pull requests the store held of it are removed, since the issue changed in Jira since they were read; it is stored without its linked commits. It is asked about again at the next sync.\n"
            : $"Jira: the development links of issue {fake2} could not be read ({refused}): the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read; that Jira listed no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.\n");

        // The next sync asks about FAKE-2 again, and Jira refuses it again. Unchanged, it keeps what it held
        // once more; changed, the store holds nothing of it any more, and says so as it always has.
        pipeline.Error.GetStringBuilder().Clear();
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await pipeline.RunAllAsync(["sync"], ["derive"]);
        await Assert.That(pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { fake2 });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { changedSince ? "partial, pairs 1" : "complete, pairs 2" });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(changedSince
            ? $"Jira: the development links of issue {fake2} could not be read ({refused}). It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n"
            : $"Jira: the development links of issue {fake2} could not be read ({refused}): the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read; that Jira listed no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.\n");

        // Once Jira answers, the next read reads FAKE-2 whole.
        refusing = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests read, commits read" });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { "complete, pairs 2" });
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task When_Jira_refuses_an_issues_commits_what_the_store_held_of_them_is_kept_only_while_the_issue_has_not_changed_since(bool changedSince)
    {
        // Owner decisions D142 and D156. Jira also lists FAKE-2's commit, which its pull request holds: a
        // candidate that agrees with the link. Read whole.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        pipeline.Jira.LinkCommit("FAKE-2", Sha(2));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: 0 linked, 0 candidates, no lookup", "FAKE-2: 1 linked, 1 candidates, single candidate" });

        // FAKE-2 changes in Jira, or does not. At a backfill Jira gives FAKE-2's pull requests and refuses its commits.
        if (changedSince)
        {
            pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-2").Reestimated(Local(2026, 1, 20, 9), 3);
        }

        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        var refusing = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => refusing && request.Query["issueId"] == fake2 && request.Query["dataType"] == "repository",
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(0);
        await pipeline.RunAllAsync(["derive"]);

        // Unchanged, FAKE-2 keeps its commit and its candidate, and the numbers of the commits rest on a full
        // read. Changed since, it loses them, and those numbers are read in part. Either way its pull request
        // links were read, and the first two tables rest on them.
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", changedSince ? "FAKE-2: pull requests read, commits failed" : "FAKE-2: pull requests read, commits kept" });
        await Assert.That((await pipeline.QueryAsync<string>(Candidates)).ToArray()).IsEquivalentTo(changedSince
            ? new[] { "FAKE-1: 0 linked, 0 candidates, no lookup", "FAKE-2: 0 linked, 0 candidates, incomplete" }
            : new[] { "FAKE-1: 0 linked, 0 candidates, no lookup", "FAKE-2: 1 linked, 1 candidates, single candidate" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { changedSince ? "evidence complete, commits partial" : "evidence complete, commits complete" });

        var refused = $"Jira answered 403 (Forbidden) to GET rest/dev-status/latest/issue/detail?issueId={fake2}&applicationType={FakeJira.GitHubInstanceType}&dataType=repository.";
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(changedSince
            ? $"Jira: the commits among the development links of issue {fake2} could not be read ({refused}): the linked commits the store held of it are removed, since the issue changed in Jira since they were read. It is asked about again at the next sync.\n"
            : $"Jira: the commits among the development links of issue {fake2} could not be read ({refused}): the linked commits the store held of it are kept, since the issue has not changed in Jira since they were read. It is asked about again at the next sync.\n");

        // The next sync asks for FAKE-2's commits again, and for nothing else; Jira refuses them again.
        pipeline.Error.GetStringBuilder().Clear();
        var asked = pipeline.Jira.DevelopmentDetailsAskedFor.Count;
        await pipeline.RunAllAsync(["sync"], ["derive"]);
        await Assert.That(pipeline.Jira.DevelopmentDetailsAskedFor.Skip(asked).ToArray()).IsEquivalentTo(new[] { $"{fake2} {FakeJira.GitHubInstanceType} repository" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { changedSince ? "evidence complete, commits partial" : "evidence complete, commits complete" });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(changedSince
            ? $"Jira: the commits among the development links of issue {fake2} could not be read ({refused}). It is stored without them, so no commit of it is looked for in the commit histories; they are asked for again at the next sync.\n"
            : $"Jira: the commits among the development links of issue {fake2} could not be read ({refused}): the linked commits the store held of it are kept, since the issue has not changed in Jira since they were read. It is asked about again at the next sync.\n");

        // Once Jira answers, the next read reads FAKE-2's commits whole.
        refusing = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests read, commits read" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits complete" });
    }

    [Test]
    public async Task While_Jira_answers_the_commits_in_another_shape_every_sync_ends_with_an_error_though_the_unchanged_issues_keep_their_commits()
    {
        // Owner decisions D140, D145, D153 and D156. Three issues, each with a pull request Jira lists and a
        // commit Jira lists that the pull request holds. Read whole. Then Jira answers every issue's commits
        // in a shape the tool does not read, and nothing changes in Jira.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["dataType"] == "repository",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"repositories":"Synthetic text of another shape"}]}"""));
        const string Said = "Jira's development detail answered in a shape this tool does not understand (InvalidOperationException).";
        string Kept(string key) =>
            $"Jira: the commits among the development links of issue {pipeline.Jira.IdOf(key)} could not be read ({Said}): "
            + "the linked commits the store held of it are kept, since the issue has not changed in Jira since they were read. It is asked about again at the next sync.\n";
        const string CommitsUntil = "Until a read of the commits Jira lists ends without failing, a report says that their last read failed.\n";

        // A backfill asks about all three again. Each keeps its commits, and each is a new failure: the third
        // in a row stops the read of the commits, which fails. The pull request links are read whole.
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
            + $"{Said} Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose linked commits could not be read, so no more of them were asked for in this read. "
            + "The linked commits of 0 of 3 issues were read before that and are stored, and the next sync reads the rest. " + CommitsUntil);

        // At every sync after it the three are asked about again, and none of them counts toward three in a
        // row, since its last read failed too: the read comes to its end with three issues asked for their
        // commits and none answered, which is a failed read (D140, D153). The command ends with an error each
        // time (D145), and every issue keeps its commits all along.
        foreach (var sync in new[] { 1, 2 })
        {
            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
                Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
                + "Jira was asked for the linked commits of 3 issues and gave none of them, so the read of them failed. "
                + "Each is asked about again at the next sync, and the lines above say what the store kept of each. " + CommitsUntil);
        }

        // So the numbers of the commits rest on every issue's commits as of its last change, and the table of
        // what was read says that their last read failed.
        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits kept", "FAKE-2: pull requests read, commits kept", "FAKE-3: pull requests read, commits kept" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits complete" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state FROM first_commit_source ORDER BY position")).ToArray())
            .IsEquivalentTo(new[] { "github: read", "jira development links: read", "jira commit links: failed read" });
    }

    [Test]
    public async Task When_the_endpoint_is_gone_at_a_backfill_the_unchanged_issues_keep_what_they_held_and_every_sync_ends_with_an_error()
    {
        // Owner decisions D140, D154 and D156. Three issues of sprint 41, each with a pull request Jira lists,
        // read whole. Then Jira answers every summary with 404, and nothing changes in Jira.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.NotFound));
        string Refused(string key) => $"Jira answered 404 (NotFound) to {SummaryRequest(pipeline.Jira.IdOf(key))}.";
        string Kept(string key) =>
            $"Jira: the development links of issue {pipeline.Jira.IdOf(key)} could not be read ({Refused(key)}): "
            + "the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read; that Jira listed no linked commits of it is kept, since the issue has not changed in Jira since it last gave them. It is asked about again at the next sync.\n";
        const string BothUntil = "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.\n";

        // At the backfill each issue keeps what it held. The third is the third new failure in a row, and the
        // read is stopped there: its line says what it kept, and the read's own message says what stopped it.
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
            + $"{Refused("FAKE-3")} Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose development links could not be read, so the read was stopped. "
            + "The development links of 0 of 3 issues were read before that and are stored, and the next sync reads the rest. " + BothUntil);

        // At the next sync none of them counts toward three in a row, and the read comes to its end with none
        // answered, which is a failed read (D140): it says that the store kept what each line says.
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
            + "Jira was asked for the development links of 3 issues and gave none of them, so the read of them failed. "
            + "Each is asked about again at the next sync, and the lines above say what the store kept of each. " + BothUntil);

        // Every issue keeps its pull request, and the sprint's rows rest on links as of each issue's last change.
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests kept, commits kept", "FAKE-2: pull requests kept, commits kept", "FAKE-3: pull requests kept, commits kept" });
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits complete" });
        await Assert.That((await pipeline.QueryAsync<long>("SELECT attributed_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'")).ToArray())
            .IsEquivalentTo(new[] { 3L });
    }

    [Test]
    public async Task After_a_backfill_that_gave_up_at_its_first_issue_the_issues_it_did_not_come_to_are_not_held_and_their_sprints_rows_are_read_in_part()
    {
        // Owner decisions D137 and D154. FAKE-1 is delivered in sprint 41, FAKE-2 and FAKE-3 in sprint 42.
        // Each has a pull request Jira lists and a commit Jira lists that the pull request holds. Read whole.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprints41And42();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var (number, monday) in new[] { (1, Local(2026, 1, 5, 9)), (2, Local(2026, 1, 19, 11)), (3, Local(2026, 1, 19, 11)) })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", monday).AssignedTo(People.One).InSprints(number == 1 ? 41 : 42)
                .Moved(monday.AddDays(1), Workflow.Development)
                .Moved(monday.AddDays(3), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, monday.AddDays(1).AddHours(3)).Commit(Sha(number), authored: monday.AddDays(1).AddHours(1));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        const string BySprint =
            "SELECT sprint_id || ': evidence ' || coverage || ', commits ' || commit_link_coverage FROM first_commit_evidence_per_sprint WHERE sprint_id IN ('41', '42') AND population = 'delivered' ORDER BY sprint_id";
        await Assert.That((await pipeline.QueryAsync<string>(BySprint)).ToArray()).IsEquivalentTo(new[] { "41: evidence complete, commits complete", "42: evidence complete, commits complete" });

        // A backfill asks about every issue again, and the client gives up at the first: FAKE-1 has not
        // changed and keeps what it held. The backfill did not come to FAKE-2 and FAKE-3: what the store
        // holds of them was read before it, and is not what the numbers rest on until they are read again.
        var first = pipeline.Jira.IdOf("FAKE-1");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == first,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await pipeline.RunAllAsync(["derive"]);

        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[]
        {
            "FAKE-1: pull requests kept, commits kept",
            "FAKE-2: pull requests read before backfill, commits read before backfill",
            "FAKE-3: pull requests read before backfill, commits read before backfill",
        });
        await Assert.That((await pipeline.QueryAsync<string>(BySprint)).ToArray()).IsEquivalentTo(new[] { "41: evidence complete, commits complete", "42: evidence partial, commits partial" });
    }

    [Test]
    [Arguments(HttpStatusCode.Forbidden)]
    [Arguments(HttpStatusCode.Unauthorized)]
    public async Task On_a_store_whose_update_times_an_earlier_backfill_cleared_what_an_issue_held_is_removed_as_before_without_saying_that_it_changed(HttpStatusCode answer)
    {
        // A backfill of a build before owner decision D154 kept each read's state and cleared the issue's update
        // time it was read at. Whether an issue changed since its links were read is then not known, so what the
        // store held of it is not kept when Jira refuses its answer (403) or the client gives up at it (401), as
        // before D156; and the console does not say that the issue changed.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await pipeline.ExecuteAsync("UPDATE jira_link_read SET issue_updated = NULL; UPDATE jira_commit_read SET issue_updated = NULL;");

        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == fake2,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", answer));
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(answer == HttpStatusCode.Forbidden ? 0 : 1);
        await pipeline.RunAllAsync(["derive"]);

        await Assert.That((await pipeline.QueryAsync<long>($"SELECT COUNT(*) FROM jira_pull_request_link WHERE issue_id = '{fake2}'")).ToArray()).IsEquivalentTo(new[] { 0L });
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests failed, commits failed" });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { "partial, pairs 1" });

        const string Removed = "the linked pull requests the store held of it are removed, since it is not known whether the issue changed in Jira since they were read; it is stored without its linked commits. It is asked about again at the next sync.";
        await Assert.That(pipeline.Error.ToString()).Contains(answer == HttpStatusCode.Forbidden
            ? $"Jira: the development links of issue {fake2} could not be read (Jira answered 403 (Forbidden) to {SummaryRequest(fake2)}.): {Removed}"
            : $"The read stopped at issue {fake2}: {Removed}");
        await Assert.That(pipeline.Error.ToString()).DoesNotContain("since the issue changed in Jira");
    }

    [Test]
    public async Task After_a_backfill_at_which_Jira_refused_an_unchanged_issue_the_report_does_not_say_that_every_issues_links_were_read_again()
    {
        // Review of ticket 09, finding 2. Both issues are read whole, and the section says how current Jira's
        // links and commits are.
        await using var pipeline = new PipelineHarness();
        var github = AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        const string LinksNote = "- Jira's development links are as of each issue's last change in Jira";
        const string CommitsNote = "- The commits Jira lists are as of each issue's last change in Jira";
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(LinksNote).And.Contains(CommitsNote);

        // Pull request 7405 is then linked to FAKE-2 in Jira, without moving its update time, and at a backfill
        // Jira refuses FAKE-2's summary. FAKE-2 keeps what it held (owner decision D156), and 7405 is not seen.
        github.AddPullRequest(7405, Accounts.AuthorOne, Local(2026, 1, 8, 10)).Commit(Sha(5), authored: Local(2026, 1, 7, 11));
        pipeline.Jira.LinkPullRequest("FAKE-2", FakeGitHub.PullRequestWebUrl(7405));
        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        var refusing = true;
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => refusing && request.Query["issueId"] == fake2,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(0);
        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<long>($"SELECT pr_number FROM jira_pull_request_link WHERE issue_id = '{fake2}'")).ToArray()).IsEquivalentTo(new[] { 7402L });

        // The numbers rest on what FAKE-2 held, so the table says that both kinds are held for every issue.
        // But FAKE-2's links and commits were not read again at the backfill, so neither note is written,
        // and the metric view counts FAKE-2 as held through a read that kept what it held.
        var afterTheBackfill = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(afterTheBackfill)
            .Contains("| Pull requests Jira lists | held for every issue | held for every issue |\n")
            .And.Contains("| Commits Jira lists | held for every issue | held for every issue |\n");
        await Assert.That(afterTheBackfill).DoesNotContain(LinksNote).And.DoesNotContain(CommitsNote);
        const string Kept = "SELECT source || ': ' || kept_issue_count FROM first_commit_source_per_sprint WHERE sprint_id = '41' ORDER BY source_position";
        await Assert.That((await pipeline.QueryAsync<string>(Kept)).ToArray()).IsEquivalentTo(new[] { "github: 0", "jira development links: 1", "jira commit links: 1" });

        // Once Jira answers, the next read reads FAKE-2 whole, sees 7405, and both notes are written again.
        refusing = false;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<long>($"SELECT pr_number FROM jira_pull_request_link WHERE issue_id = '{fake2}' ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[] { 7402L, 7405L });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(LinksNote).And.Contains(CommitsNote);
        await Assert.That((await pipeline.QueryAsync<string>(Kept)).ToArray()).IsEquivalentTo(new[] { "github: 0", "jira development links: 0", "jira commit links: 0" });
    }

    [Test]
    [Arguments("the issue changed and the next read did not come to it")]
    [Arguments("the configured repositories changed")]
    public async Task An_issue_kept_at_a_backfill_counts_among_those_held_through_a_kept_read_only_while_it_holds_them(string since)
    {
        // Review of ticket 10, finding 1. Both issues are read whole, and at a backfill Jira refuses FAKE-2's
        // summary while it is unchanged: FAKE-2 keeps what it held, of both kinds, and is counted as such.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var (fake1, fake2) = (pipeline.Jira.IdOf("FAKE-1"), pipeline.Jira.IdOf("FAKE-2"));
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == fake2,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(0);
        const string Sources =
            "SELECT source || ': ' || state || ', kept ' || kept_issue_count FROM first_commit_source_per_sprint WHERE sprint_id = '41' AND source LIKE 'jira%' ORDER BY source_position";
        await pipeline.RunAllAsync(["derive"]);
        await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "jira development links: read, kept 1", "jira commit links: read, kept 1" });

        if (since == "the issue changed and the next read did not come to it")
        {
            // Both issues change in Jira, and the next sync gives up at FAKE-1, before it comes to FAKE-2, whose
            // rows stay kept with the update time they were read at. FAKE-2 holds neither kind as it is now.
            foreach (var key in new[] { "FAKE-1", "FAKE-2" })
            {
                pipeline.Jira.Issues.Single(issue => issue.Key == key).Reestimated(Local(2026, 1, 20, 9), 3);
            }

            pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == fake1,
                StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.Unauthorized));
            await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
            await pipeline.RunAllAsync(["derive"]);
            await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
                .IsEquivalentTo(new[] { "FAKE-1: pull requests failed, commits failed", "FAKE-2: pull requests kept, commits kept" });

            // Neither kind is held for FAKE-2, so the rows are read in part, and no issue is counted as one that
            // holds them through a kept read.
            await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "jira development links: partial, kept 0", "jira commit links: partial, kept 0" });
        }
        else
        {
            // A repository is added to GitHub's list, and the figures are derived again without a sync: the links
            // were matched against the old list, so they are held for no issue, and FAKE-2 is not counted for them.
            // The commits are matched by SHA alone and stay held (owner decision D155), FAKE-2's through its kept read.
            ((System.Text.Json.Nodes.JsonArray)pipeline.Config["github"]!["repositories"]!).Add("fake-org/fake-added-later");
            await pipeline.RunAllAsync(["derive"]);
            await Assert.That((await pipeline.QueryAsync<string>(Sources)).ToArray()).IsEquivalentTo(new[] { "jira development links: partial, kept 0", "jira commit links: read, kept 1" });
        }
    }

    [Test]
    public async Task The_line_of_an_issue_whose_answer_is_not_understood_and_of_which_the_store_held_nothing_names_the_issue()
    {
        // Owner decision D161, ticket 09's review finding 5. FAKE-1 and FAKE-2 are new to the store, and Jira
        // answers FAKE-2's pull request detail in a shape the tool does not read: the store held nothing of it,
        // and the message of the failure quotes no request that would name it.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["issueId"] == fake2 && request.Query["dataType"] == "pullrequest",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"pullRequests":"Synthetic text of another shape"}]}"""));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira: the pull requests among the development links of issue {fake2} could not be read (Jira's development detail answered in a shape this tool does not understand (InvalidOperationException).). "
            + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n");
    }

    [Test]
    public async Task A_backfill_asks_about_the_kept_issues_after_the_others_and_three_of_them_do_not_stop_it()
    {
        // Owner decision D160, review of ticket 09, finding 1. FAKE-1 to FAKE-4 are delivered in sprint 41, each
        // with a pull request Jira lists and a commit Jira lists that the pull request holds. Read whole.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3, 4 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
            pipeline.Jira.LinkCommit($"FAKE-{number}", Sha(number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Jira then refuses FAKE-1, FAKE-2 and FAKE-3 at every read and answers FAKE-4; nothing changes in Jira.
        // A first backfill comes to the three first and keeps each, and the third, a new failure in a row,
        // stops it. A sync then reads FAKE-4 and keeps the three again.
        string[] refused = [.. new[] { "FAKE-1", "FAKE-2", "FAKE-3" }.Select(pipeline.Jira.IdOf)];
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => refused.Contains(request.Query["issueId"]),
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await pipeline.RunAllAsync(["sync"]);
        string[] keptAndRead = ["FAKE-1: pull requests kept, commits kept", "FAKE-2: pull requests kept, commits kept", "FAKE-3: pull requests kept, commits kept", "FAKE-4: pull requests read, commits read"];
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(keptAndRead);

        // The next backfill asks about FAKE-4 first and about the three kept issues after it, the one asked
        // longest ago first; their failing again does not count toward three in a row, so it reads to its end.
        pipeline.Error.GetStringBuilder().Clear();
        var asked = pipeline.Jira.DevelopmentSummariesAskedFor.Count;
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(0);
        await Assert.That(string.Join(", then ", pipeline.Jira.DevelopmentSummariesAskedFor.Skip(asked)))
            .IsEqualTo(string.Join(", then ", new[] { "FAKE-4", "FAKE-1", "FAKE-2", "FAKE-3" }.Select(pipeline.Jira.IdOf)));
        await Assert.That(pipeline.Error.ToString()).DoesNotContain("third issue in a row");

        // FAKE-4 was read at the backfill and the three kept what they held: sprint 41's rows rest on all four.
        await pipeline.RunAllAsync(["derive"]);
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(keptAndRead);
        await Assert.That((await pipeline.QueryAsync<string>(Coverages)).ToArray()).IsEquivalentTo(new[] { "evidence complete, commits complete" });
    }

    [Test]
    public async Task The_issue_at_which_the_read_of_the_pull_requests_alone_stops_has_its_line_that_says_they_were_kept()
    {
        // Owner decision D156, and review of ticket 09, finding 4: the kind that stops here alone. Three issues
        // of sprint 41, each with a pull request Jira lists and no commit, read whole. Then Jira answers every
        // pull request detail in a shape the tool does not read; its summaries list no commit, which is read.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["dataType"] == "pullrequest",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"pullRequests":"Synthetic text of another shape"}]}"""));
        const string Said = "Jira's development detail answered in a shape this tool does not understand (InvalidOperationException).";
        string Kept(string key) =>
            $"Jira: the pull requests among the development links of issue {pipeline.Jira.IdOf(key)} could not be read ({Said}): "
            + "the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read. It is asked about again at the next sync.\n";

        // A backfill asks about all three again. Each keeps its pull request; the third is the third new
        // failure in a row of the pull requests, and has its line as the first two have.
        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Kept("FAKE-1") + Kept("FAKE-2") + Kept("FAKE-3")
            + $"{Said} Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose linked pull requests could not be read, so no more of them were asked for in this read. "
            + "The linked pull requests of 0 of 3 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of the pull requests Jira lists ends without failing, a report says that their last read failed.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests kept, commits read", "FAKE-2: pull requests kept, commits read", "FAKE-3: pull requests kept, commits read" });
    }

    [Test]
    public async Task The_issue_at_which_one_summary_failure_stops_both_kinds_has_one_line_that_says_what_became_of_each()
    {
        // Review of ticket 09, finding 4. Three issues of sprint 41, each with a pull request Jira lists and no
        // commit, read whole. All three change in Jira, and Jira answers every summary with 404. At the third,
        // both kinds stop: its pull request is removed, and it held no commit, so its commits are said only on
        // its own line.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        var github = FakeGitHub.For(pipeline);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
            github.AddPullRequest(7400 + number, Accounts.AuthorOne, Local(2026, 1, 6, 12)).Commit(Sha(number), authored: Local(2026, 1, 6, 10));
            pipeline.Jira.LinkPullRequest($"FAKE-{number}", FakeGitHub.PullRequestWebUrl(7400 + number));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.Issues.Single(issue => issue.Key == $"FAKE-{number}").Reestimated(Local(2026, 1, 20, 9 + number), 3);
        }

        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, _ => true,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic message"],"errors":{}}""", HttpStatusCode.NotFound));
        string Refused(string key) => $"Jira answered 404 (NotFound) to {SummaryRequest(pipeline.Jira.IdOf(key))}.";
        string Removed(string key) =>
            $"Jira: the development links of issue {pipeline.Jira.IdOf(key)} could not be read ({Refused(key)}): "
            + "the linked pull requests the store held of it are removed, since the issue changed in Jira since they were read; it is stored without its linked commits. It is asked about again at the next sync.\n";

        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            Removed("FAKE-1") + Removed("FAKE-2") + Removed("FAKE-3")
            + $"{Refused("FAKE-3")} Issue {pipeline.Jira.IdOf("FAKE-3")} was the third issue in a row whose development links could not be read, so the read was stopped. "
            + "The development links of 0 of 3 issues were read before that and are stored, and the next sync reads the rest. "
            + "Until a read of Jira's development links ends without failing, a report says that the last read of the pull requests Jira lists and of the commits Jira lists failed.\n");
    }

    [Test]
    public async Task When_the_store_held_a_read_that_listed_nothing_of_a_changed_issue_whose_answer_Jira_refuses_nothing_is_said_to_be_removed()
    {
        // Review of ticket 09, finding 6. FAKE-3 is delivered in sprint 41, and Jira lists nothing for it: its
        // last read is one that listed no pull request and no commit. FAKE-3 then changes in Jira, and Jira
        // refuses its summary. The store held nothing of it to remove, so nothing is said to be removed.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-3", firstWorkEntry: Local(2026, 1, 8, 14), delivered: DefiningDelivery);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-3").Reestimated(Local(2026, 1, 20, 9), 3);
        var fake3 = pipeline.Jira.IdOf("FAKE-3");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == fake3,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));

        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(0);

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira: the development links of issue {fake3} could not be read (Jira answered 403 (Forbidden) to {SummaryRequest(fake3)}.). "
            + "It is stored without them, so no pull request is matched to it by a link; they are asked for again at the next sync.\n");
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray())
            .IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests read, commits read", "FAKE-3: pull requests failed, commits failed" });
    }

    [Test]
    public async Task A_pull_request_outside_the_configured_repositories_is_something_the_store_held_and_is_said_to_be_removed_when_a_changed_issue_is_refused()
    {
        // Review of ticket 09, finding 6. Jira lists for FAKE-3 only a pull request of a tool that is not
        // configured: the store keeps that the issue has one, and nothing else of it. FAKE-3 then changes in
        // Jira, and Jira refuses its summary.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        AddIssueWithABriefStart(pipeline, "FAKE-3", firstWorkEntry: Local(2026, 1, 8, 14), delivered: DefiningDelivery);
        pipeline.Jira.LinkPullRequest("FAKE-3", "https://tool.example.invalid/projects/fake-unapproved/pull-requests/7409", FakeJira.OtherInstanceType);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        pipeline.Jira.Issues.Single(issue => issue.Key == "FAKE-3").Reestimated(Local(2026, 1, 20, 9), 3);
        var fake3 = pipeline.Jira.IdOf("FAKE-3");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentSummaryPath, request => request.Query["issueId"] == fake3,
            StubHttpHandler.Json("""{"errorMessages":["Synthetic refusal"],"errors":{}}""", HttpStatusCode.Forbidden));

        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("sync")).IsEqualTo(0);

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira: the development links of issue {fake3} could not be read (Jira answered 403 (Forbidden) to {SummaryRequest(fake3)}.): "
            + "the linked pull requests the store held of it are removed, since the issue changed in Jira since they were read; it is stored without its linked commits. It is asked about again at the next sync.\n");
    }

    [Test]
    public async Task When_Jira_answers_an_unchanged_issues_pull_requests_in_a_shape_the_tool_does_not_read_what_the_store_held_of_them_is_kept()
    {
        // Owner decision D156: an answer that is not understood is that issue's failure, as a refusal is.
        await using var pipeline = new PipelineHarness();
        AddTwoIssuesWhoseOnlyRouteIsAJiraLink(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var fake2 = pipeline.Jira.IdOf("FAKE-2");
        pipeline.Jira.Handler.Override(HttpMethod.Get, FakeJira.DevelopmentDetailPath, request => request.Query["issueId"] == fake2 && request.Query["dataType"] == "pullrequest",
            StubHttpHandler.Json("""{"errors":[],"detail":[{"pullRequests":"Synthetic text of another shape"}]}"""));

        await Assert.That(await pipeline.RunAsync("backfill")).IsEqualTo(0);
        await pipeline.RunAllAsync(["derive"]);

        // FAKE-2 has not changed: it keeps its link, its first commit time and its pair. Its commits were read.
        await Assert.That((await pipeline.QueryAsync<string>(Reads)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: pull requests read, commits read", "FAKE-2: pull requests kept, commits read" });
        await Assert.That((await pipeline.QueryAsync<string>(Evidence)).ToArray()).IsEquivalentTo(new[] { "FAKE-1: 1, 2026-01-07T19:00:00.000Z, -23", "FAKE-2: 1, 2026-01-07T20:00:00.000Z, -23" });
        await Assert.That((await pipeline.QueryAsync<string>(Pairs)).ToArray()).IsEquivalentTo(new[] { "complete, pairs 2" });
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"Jira: the pull requests among the development links of issue {fake2} could not be read (Jira's development detail answered in a shape this tool does not understand (InvalidOperationException).): "
            + "the linked pull requests the store held of it are kept, since the issue has not changed in Jira since they were read. It is asked about again at the next sync.\n");
    }
}
