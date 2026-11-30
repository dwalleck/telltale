using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Pipeline.Tests.Harness.HarnessSteps;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The <c>firstCommitEvidence</c> setting (first-commit start, ticket 02; owner decisions D117, D118 and
/// D123): what it refuses, that nothing is asked, stored or reported without it, and what happens when it is
/// turned on, changed or turned off over a store that is already filled. The fixture is
/// <see cref="AddDefiningCase"/>.
/// </summary>
public class FirstCommitEvidenceSettingTests
{
    /// <summary>Stands for a secret pasted into the wrong place: nothing printed may hold any part of it.</summary>
    private const string Pasted = "synthetic-pasted";

    private const string OffsetOfSprint41 = "SELECT median_offset_hours FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'brief start'";

    /// <summary>What the store holds of the evidence: issues with a key, pull requests whose commits are stored, key rows, commit rows, and whether the last read of GitHub looked at branch names.</summary>
    private const string Stored =
        """
        SELECT (SELECT COUNT(*) FROM issue WHERE issue_key IS NOT NULL),
               (SELECT COUNT(*) FROM pull_request WHERE commits <> 'not read'),
               (SELECT COUNT(*) FROM pull_request_issue_key),
               (SELECT COUNT(*) FROM pull_request_commit),
               (SELECT issue_keys_read FROM pull_request_host WHERE host = 'github')
        """;

    /// <summary>What the store holds of Jira's development links: issues whose links were read, links, and whether a read of them is recorded.</summary>
    private const string StoredOfJirasLinks = "SELECT (SELECT COUNT(*) FROM jira_link_read), (SELECT COUNT(*) FROM jira_pull_request_link), (SELECT COUNT(*) FROM jira_link_source), (SELECT COUNT(*) FROM jira_commit_link), (SELECT COUNT(*) FROM jira_commit_read)";

    [Test]
    [Arguments("""{"excludedIssueTypeIds":["synthetic-pasted"]}""", "firstCommitEvidence.excludedIssueTypeIds: every entry must be a Jira issue type ID (digits only), and one is not.")]
    [Arguments("""{"excludedIssueTypeIds":["800001",""]}""", "firstCommitEvidence.excludedIssueTypeIds: every entry must be a Jira issue type ID (digits only), and one is not.")]
    public async Task A_setting_the_tool_cannot_use_is_refused_by_name_before_anything_is_asked_and_is_not_repeated(string evidence, string refusal)
    {
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Config["firstCommitEvidence"] = JsonNode.Parse(evidence);

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo($"The configuration file {pipeline.ConfigPath} is not valid: {refusal}\n");
        await Assert.That(pipeline.Jira.Handler.Requests).IsEmpty();
    }

    [Test]
    [Arguments("""{}""", "excludedIssueTypeIds")]
    [Arguments("""{"excludedIssueTypeIds":null}""", "excludedIssueTypeIds")]
    [Arguments("""{"excludedIssueTypeIds":[],"token":"synthetic-pasted"}""", "'token'")]
    public async Task A_setting_without_its_list_or_with_a_member_the_tool_does_not_know_is_refused_before_anything_is_asked(string evidence, string named)
    {
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Config["firstCommitEvidence"] = JsonNode.Parse(evidence);

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        // The refusal is the reader's, of this member, and repeats no value.
        await Assert.That(pipeline.Error.ToString()).Contains("telltale.json is not valid: ").And.DoesNotContain(Pasted);
        await Assert.That(pipeline.Error.ToString().Contains(named, StringComparison.OrdinalIgnoreCase)).IsTrue();
        await Assert.That(pipeline.Jira.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task The_setting_without_a_pull_request_host_is_refused_before_anything_is_asked()
    {
        // The evidence is read from pull requests: with no host it would be on and say nothing (owner decision D117).
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Config.Remove("github");

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"The configuration file {pipeline.ConfigPath} is not valid: firstCommitEvidence needs a pull request host, and none is configured: the evidence is read from pull requests. Configure github or ado, or take the setting out.\n");
        await Assert.That(pipeline.Jira.Handler.Requests).IsEmpty();
    }

    [Test]
    public async Task Without_the_setting_no_commit_is_asked_for_no_key_or_commit_is_stored_and_the_report_and_the_view_say_nothing_of_it()
    {
        // The defining case with its pull request host and without the setting: the branches hold the issue's key all the same.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Config.Remove("firstCommitEvidence");

        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        // The roster, the list, and the reviews of the two pull requests, once: nothing else is asked of GitHub.
        await Assert.That(github.CommitsAskedFor).IsEmpty();
        await Assert.That(github.Requests.Count).IsEqualTo(4 + 2);
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (0L, 0L, 0L, 0L, 0L) });
        await Assert.That((await pipeline.ReadAllFilesAsync())["store.db"]).DoesNotContain("FAKE-");
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_evidence_per_sprint")).IsEquivalentTo(new[] { 0L });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT (SELECT COUNT(*) FROM first_commit_issue) + (SELECT COUNT(*) FROM first_commit_pr) + (SELECT COUNT(*) FROM first_commit_source)")).IsEquivalentTo(new[] { 0L });
        await Assert.That(await pipeline.ReadReportAsync(41)).DoesNotContain("First commit").And.DoesNotContain("first commit");
    }

    [Test]
    public async Task Turned_on_over_a_filled_store_derive_refuses_until_a_backfill_has_fetched_the_issue_keys()
    {
        // Filled without the setting: no issue has a key, and no branch name was looked at. Beside the
        // defining case's issue there is one that was last changed in December, long before it.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.AddIssue("FAKE-2", Local(2025, 12, 1, 9));
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Turned on. The derived data is of the setting left out, and deriving again would not be enough:
        // derive stops until a backfill has fetched the keys (owner decision D123). A report says both.
        TurnOn(pipeline);
        await Assert.That(await pipeline.RunAsync("report", "--sprint", "41")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            "firstCommitEvidence in the configuration file changed since the derived data was built. Run derive first. "
            + "Before derive, run backfill: 2 issues in the store were fetched before firstCommitEvidence was turned on, so their keys are not stored, and derive stops until they are fetched again, as a backfill fetches every issue.\n");
        pipeline.Error.GetStringBuilder().Clear();

        // A sync fetches again only what changed lately, which is the defining case's issue: the older one
        // still has no key, and derive says what repairs that. The report is not written from the old derived data.
        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            "1 issue in the store was fetched before firstCommitEvidence was turned on, so its key is not stored and no pull request can be matched to it. Run backfill to fetch it again. No figures were derived.\n");
        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("report", "--sprint", "41")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            "The raw data changed since the derived data was built. Run derive first. "
            + "Before derive, run backfill: 1 issue in the store was fetched before firstCommitEvidence was turned on, so its key is not stored, and derive stops until it is fetched again, as a backfill fetches every issue.\n");

        // The sync of that run did read the pull requests anew: the last read had not looked at branch names,
        // so it went through the whole list, though nothing in it had changed, and asked for the commits of
        // the two pull requests that have a key.
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (1L, 2L, 2L, 4L, 1L) });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { FirstAttempt, Merged });

        // The backfill fetches the other key, and asks for no commit again.
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (2L, 2L, 2L, 4L, 1L) });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { FirstAttempt, Merged });
        await Assert.That((await pipeline.QueryAsync<double?>(OffsetOfSprint41)).ToArray()).IsEquivalentTo(new double?[] { -72d });
    }

    [Test]
    public async Task Turned_off_for_one_run_and_on_again_an_issue_fetched_without_its_key_meanwhile_gets_it_from_a_sync_that_fetches_it_again()
    {
        // Filled with the setting on. Then a run with the setting off fetches the defining case's issue again,
        // since it changed within two days of the newest change the store holds (owner decision D26), and
        // stores it without its key. The setting is turned on again.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        TurnOn(pipeline);

        // The refusal names the backfill, which fetches every issue, and does not say that only a backfill can help.
        await Assert.That(await pipeline.RunAsync("report", "--sprint", "41")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            "firstCommitEvidence in the configuration file changed since the derived data was built. Run derive first. "
            + "Before derive, run backfill: 1 issue in the store was fetched before firstCommitEvidence was turned on, so its key is not stored, and derive stops until it is fetched again, as a backfill fetches every issue.\n");
        pipeline.Error.GetStringBuilder().Clear();

        // A sync fetches the issue again, as the run before did, with its key: derive goes through without a backfill.
        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);
        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That((await pipeline.QueryAsync<double?>(OffsetOfSprint41)).ToArray()).IsEquivalentTo(new double?[] { -72d });
    }

    [Test]
    public async Task A_changed_list_of_issue_types_needs_a_derive_and_an_issue_of_a_type_left_out_is_in_no_number_of_the_evidence()
    {
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The issue's own type is left out. Until a derive, the views are of the old list and nothing reads them.
        TurnOn(pipeline, FakeJira.IssueTypeStoryId);
        foreach (var command in new[] { new[] { "report", "--sprint", "41" }, ["query", "SELECT * FROM first_commit_evidence_per_sprint"] })
        {
            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync(command)).IsEqualTo(1);
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
                "firstCommitEvidence in the configuration file changed since the derived data was built. Run derive first.\n");
        }

        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        // The issue is in neither population and has no pair. Jira's own figures still count it.
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, double?)>(
            "SELECT population, issue_count, attributed_issue_count, pair_count, median_offset_hours FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position")).ToArray())
            .IsEquivalentTo(new (string, long, long?, long?, double?)[] { ("delivered", 0, 0, null, null), ("brief start", 0, 0, 0, null) });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_issue")).IsEquivalentTo(new[] { 0L });
        await Assert.That(await pipeline.QueryAsync<(long, long)>("SELECT d.delivered_count, b.issue_count FROM delivered_per_sprint d JOIN cycle_starts_with_brief_visit_per_sprint b ON b.sprint_id = d.sprint_id WHERE d.sprint_id = '41'"))
            .IsEquivalentTo(new[] { (1L, 1L) });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains(
            "| All issues but the types left out | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n\n" + BetweenSprintsTableHead).And.Contains(
            "- Offset for the issues whose cycle starts with a brief visit: none has one, so there is no median. The offset is");
    }

    [Test]
    public async Task Turned_off_again_the_report_and_the_view_say_nothing_and_a_pull_request_written_since_keeps_no_key_or_commit_and_turned_on_again_they_are_read_anew()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (1L, 2L, 2L, 4L, 1L) });
        var withTheEvidence = await pipeline.ReadReportAsync(41);

        // Turned off: the next run writes each pull request as a run without the setting writes it, without
        // keys or commits, and asks for nothing. The issue changed lately, so the sync fetched it again, and
        // it is stored as a run without the setting stores it, without its key.
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (0L, 0L, 0L, 0L, 0L) });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { FirstAttempt, Merged });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_evidence_per_sprint")).IsEquivalentTo(new[] { 0L });
        var withoutIt = await pipeline.ReadReportAsync(41);
        await Assert.That(withoutIt).IsEqualTo(withTheEvidence.Replace("\n" + SectionOf(withTheEvidence), "", StringComparison.Ordinal));

        // Turned on again, with the backfill D123 asks for: the keys and the commits are read anew, and the report is what it was.
        TurnOn(pipeline);
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (1L, 2L, 2L, 4L, 1L) });
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { FirstAttempt, Merged, FirstAttempt, Merged });
        await Assert.That(await pipeline.ReadReportAsync(41)).IsEqualTo(withTheEvidence);
    }

    [Test]
    public async Task The_first_sync_with_the_setting_off_reads_the_whole_list_once_and_removes_every_listed_pull_requests_keys_and_commits()
    {
        // Final review, finding 20; owner decision D128 as its words are: what was stored stays until its row
        // is next written. The defining case's two pull requests and three more, read with the setting on, on
        // pages of two: three pages. A sync with nothing new reads the first page only.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        github.PageSize = 2;
        foreach (var number in new[] { 7501, 7502, 7503 })
        {
            github.AddPullRequest(number, Accounts.AuthorTwo, Local(2025, 12, 1, 9)).Commit(Sha(number), authored: Local(2025, 12, 1, 8));
        }

        await pipeline.RunAllAsync(["run", "--sprint", "41"], ["sync"]);
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_commit")).IsEquivalentTo(new[] { 7L });
        static int ListPages(FakeGitHub github) => github.Requests.Count(request => request.Path.EndsWith("/pulls", StringComparison.Ordinal));
        var before = ListPages(github);

        // Turned off. Every stored pull request with keys or commits differs from what a read without the
        // setting gives, so the first sync writes every one the list gives again, and reads the list to its
        // end to do it: the keys and commits of all five are gone. The sync after it reads one page again.
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(ListPages(github) - before).IsEqualTo(3);
        await Assert.That(await pipeline.QueryAsync<long>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key) + (SELECT COUNT(*) FROM pull_request_commit)")).IsEquivalentTo(new[] { 0L });
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(ListPages(github) - before).IsEqualTo(4);

        // Turned on again: every pull request's commits are asked for, as over any store filled without the
        // setting (a history of three commits on pages of two is two requests).
        TurnOn(pipeline);
        var asked = github.CommitsAskedFor.Count;
        await pipeline.RunAllAsync(["sync"]);
        await Assert.That(github.CommitsAskedFor.Skip(asked).Distinct().Order().ToArray()).IsEquivalentTo(new[] { FirstAttempt, Merged, 7501, 7502, 7503 });
    }

    [Test]
    public async Task A_rerun_of_discover_keeps_the_setting_as_the_file_has_it()
    {
        await using var pipeline = new PipelineHarness();
        await pipeline.RunWithFilesAsTheyAreAsync(DiscoverTests.FirstDiscover);
        var evidence = JsonNode.Parse("""{"excludedIssueTypeIds":["800009"]}""")!;
        await EditWrittenConfigAsync(pipeline, config =>
        {
            config["github"] = JsonNode.Parse("""{"apiUrl":"https://github.example.invalid/api/v3/","repositories":["fake-org/fake-sample"]}""");
            config["firstCommitEvidence"] = evidence.DeepClone();
        });

        var exit = await pipeline.RunWithFilesAsTheyAreAsync("discover");

        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That((await ReadWrittenConfigAsync(pipeline))["firstCommitEvidence"]!.ToJsonString()).IsEqualTo(evidence.ToJsonString());
    }

    [Test]
    [Arguments("the host is no longer configured")]
    [Arguments("the list no longer gives the pull request")]
    public async Task A_backfill_with_the_setting_off_leaves_no_key_and_no_commit_also_of_a_pull_request_it_does_not_read_again(string why)
    {
        // Owner decision D128. Filled with the setting on: the issue's key, two key rows, four commits, and
        // of Jira's development links the issue's read, one link, what the read came to, a commit Jira
        // lists for the issue, which is in no pull request, and the read of the issue's commits.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.LinkPullRequest("FAKE-1", FakeGitHub.PullRequestWebUrl(FirstAttempt));
        pipeline.Jira.LinkCommit("FAKE-1", Sha(900));
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (1L, 2L, 2L, 4L, 1L) });
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(StoredOfJirasLinks)).ToArray()).IsEquivalentTo(new[] { (1L, 1L, 1L, 1L, 1L) });
        await Assert.That(await pipeline.ReadDatabaseBytesAsync()).Contains("FAKE-1").And.Contains(Sha(3)).And.Contains(Sha(900));

        // The setting is taken out, and the backfill that follows does not write the pull requests again:
        // either nothing is asked of GitHub any more, or GitHub's list no longer gives them.
        pipeline.Config.Remove("firstCommitEvidence");
        if (why == "the host is no longer configured")
        {
            pipeline.Config.Remove("github");
        }
        else
        {
            github.NotGivenByTheList.UnionWith([FirstAttempt, Merged]);
        }

        await pipeline.RunAllAsync(["backfill"]);

        // The pull requests are still stored, and nothing of the evidence is: no key, no key row, no commit,
        // in a table or in the bytes of the file.
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request")).IsEquivalentTo(new[] { 2L });
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (0L, 0L, 0L, 0L, 0L) });
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(StoredOfJirasLinks)).ToArray()).IsEquivalentTo(new[] { (0L, 0L, 0L, 0L, 0L) });
        var bytes = await pipeline.ReadDatabaseBytesAsync();
        await Assert.That(bytes).DoesNotContain("FAKE-");
        await Assert.That(github.Shas.Append(Sha(900)).Where(sha => bytes.Contains(sha, StringComparison.OrdinalIgnoreCase))).IsEmpty();
    }

    [Test]
    public async Task Until_a_backfill_or_until_its_row_is_written_again_what_was_stored_with_the_setting_on_stays_and_is_in_no_report()
    {
        // Owner decision D128. Beside the defining case, an issue last changed in December. The setting is
        // taken out and a sync follows: it fetches again what changed lately and stops the list of pull
        // requests at nothing, since both are on its one page and are written without keys or commits.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddIssue("FAKE-2", Local(2025, 12, 1, 9));
        await pipeline.RunAllAsync(["backfill"], ["run", "--sprint", "41"]);
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (2L, 2L, 2L, 4L, 1L) });

        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The old issue was not fetched again and keeps its key. Nothing shows it: the report has no section and the view no rows.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT issue_key FROM issue WHERE issue_key IS NOT NULL")).ToArray()).IsEquivalentTo(new[] { "FAKE-2" });
        await Assert.That(await pipeline.ReadReportAsync(41)).DoesNotContain("First commit").And.DoesNotContain("FAKE-");
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM first_commit_evidence_per_sprint")).IsEquivalentTo(new[] { 0L });

        // The next backfill, still without the setting, leaves no key.
        await pipeline.RunAllAsync(["backfill"]);
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long, long)>(Stored)).ToArray()).IsEquivalentTo(new[] { (0L, 0L, 0L, 0L, 0L) });
    }

    [Test]
    [Arguments("the store was never derived", "The store has no derived data yet. Run derive first.")]
    [Arguments("another version derived it", "The derived data in the store was built by another version of this tool. Run derive first.")]
    [Arguments("only the setting changed", "firstCommitEvidence in the configuration file changed since the derived data was built. Run derive first.")]
    [Arguments("the raw data changed too", "The raw data changed since the derived data was built. Run derive first.")]
    public async Task Every_refusal_that_names_derive_names_the_backfill_before_it_while_an_issue_has_no_key(string state, string refusal)
    {
        // A store filled without the setting, and the setting turned on over it: derive would stop and ask
        // for a backfill (owner decision D123), whichever reason report and query have to send the owner to derive.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Jira.AddIssue("FAKE-2", Local(2025, 12, 1, 9));
        pipeline.Config.Remove("firstCommitEvidence");
        await pipeline.RunAllAsync(state == "the store was never derived" ? [["backfill"]] : [["backfill"], ["derive"]]);
        if (state == "another version derived it")
        {
            await pipeline.ExecuteAsync("UPDATE run SET objects_version = 'synthetic-other-version';");
        }

        TurnOn(pipeline);
        if (state == "the raw data changed too")
        {
            // A sync with the setting on stores the key of the issue that changed lately, and not the other's.
            await pipeline.RunAllAsync(["sync"]);
        }

        var missing = state == "the raw data changed too"
            ? "1 issue in the store was fetched before firstCommitEvidence was turned on, so its key is not stored, and derive stops until it is fetched again, as a backfill fetches every issue."
            : "2 issues in the store were fetched before firstCommitEvidence was turned on, so their keys are not stored, and derive stops until they are fetched again, as a backfill fetches every issue.";
        foreach (var command in new[] { new[] { "report", "--sprint", "41" }, ["query", "SELECT * FROM delivered_per_sprint"] })
        {
            pipeline.Error.GetStringBuilder().Clear();
            await Assert.That(await pipeline.RunAsync(command)).IsEqualTo(1);
            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo($"{refusal} Before derive, run backfill: {missing}\n");
        }

        // With every key in the store the refusal is the plain one: derive is then enough.
        await pipeline.RunAllAsync(["backfill"]);
        if (state == "another version derived it")
        {
            await pipeline.RunAllAsync(["derive"]);
            await pipeline.ExecuteAsync("UPDATE run SET objects_version = 'synthetic-other-version';");
        }

        pipeline.Error.GetStringBuilder().Clear();
        await Assert.That(await pipeline.RunAsync("report", "--sprint", "41")).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo($"{(state == "only the setting changed" ? "The raw data changed since the derived data was built. Run derive first." : state == "the raw data changed too" ? "The raw data changed since the derived data was built. Run derive first." : refusal)}\n");
    }
}
