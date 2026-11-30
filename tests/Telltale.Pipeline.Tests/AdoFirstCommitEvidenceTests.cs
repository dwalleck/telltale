using System.Text.Json.Nodes;
using Telltale.Core.Secrets;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The first-commit evidence read from Azure DevOps alone (first-commit start, ticket 05; GLOSSARY: First
/// attributed PR commit): the same second reading as from GitHub, without a GitHub token, a review or a
/// merge. The synthetic host is <see cref="FakeAdo"/>; sprint 41 runs from Monday 5 January to Monday
/// 19 January 2026.
/// </summary>
public class AdoFirstCommitEvidenceTests
{
    /// <summary>The delivered issues of sprint 41: how many there are, have an attributed pull request, have one opened by the delivery and have a first commit time, and what the numbers rest on.</summary>
    private const string Coverage =
        "SELECT issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered'";

    /// <summary>Sprint 41 with the evidence turned on, a synthetic Azure DevOps, and no GitHub: neither the setting nor the token.</summary>
    private static FakeAdo AddAzureDevOpsAlone(PipelineHarness pipeline)
    {
        pipeline.Jira.AddSprint41();
        TurnOn(pipeline);
        pipeline.Secrets.Remove(SecretName.GitHubToken);
        return FakeAdo.For(pipeline);
    }

    [Test]
    public async Task With_Azure_DevOps_alone_and_no_GitHub_token_an_open_pull_request_nobody_reviewed_is_the_issues_by_the_key_in_its_branch_name()
    {
        // One issue, in Development from Tuesday 09:00 and delivered on Thursday. Its pull request was opened
        // on Tuesday at noon from a branch that holds the issue's key, and is still open: no vote, no
        // comment, no completion. Its one commit was written that morning at 10:00.
        await using var pipeline = new PipelineHarness();
        var ado = AddAzureDevOpsAlone(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 6, 9), Workflow.Development)
            .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        ado.AddPullRequest(1, AdoIdentities.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-work").Commit(Sha(1), authored: Local(2026, 1, 6, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The key is kept with where it was found, the pull request is the issue's first, and its commit gives the time.
        await Assert.That((await pipeline.QueryAsync<(string, string, long, string, string)>("SELECT host, repository, pr_number, route, issue_key FROM pull_request_issue_key")).ToArray())
            .IsEquivalentTo(new[] { ("ado", FakeAdo.RepositoryKey, 1L, "branch", "FAKE-1") });
        await Assert.That((await pipeline.QueryAsync<(string, string?, string?, string, long)>(
            "SELECT p.host, r.merged, r.closed, p.earliest_commit, p.selected FROM first_commit_pr p JOIN pull_request r ON r.host = p.host AND r.repository = p.repository AND r.pr_number = p.pr_number")).ToArray())
            .IsEquivalentTo(new (string, string?, string?, string, long)[] { ("ado", null, null, "2026-01-06T16:00:00.000Z", 1L) });
        await Assert.That(await pipeline.QueryAsync<long>("SELECT COUNT(*) FROM pull_request_event")).IsEquivalentTo(new[] { 0L });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, long?, string)[] { (1, 1, 1, 1, "complete") });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("| All issues | 1 | 1 | 1 | 1 | 0 |");

        // Nothing was asked of GitHub: every request went to Jira or to Azure DevOps.
        await Assert.That(pipeline.Jira.Handler.Requests.Where(request => request.Path.StartsWith("/api/v3/", StringComparison.Ordinal))).IsEmpty();
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { 1 });
    }

    [Test]
    public async Task The_defining_case_read_from_Azure_DevOps_gives_the_section_GitHub_gives_with_the_author_time_from_the_last_answer_of_the_history()
    {
        // The defining case twice: its two pull requests on GitHub, and on Azure DevOps, where the host gives
        // two commits an answer, so the first attempt's three commits are two answers and the Monday commit
        // is in the second.
        await using var onGitHub = new PipelineHarness();
        await using var onAzureDevOps = new PipelineHarness();
        AddDefiningCase(onGitHub);
        var ado = AddDefiningCaseOnAzureDevOps(onAzureDevOps);
        onAzureDevOps.Secrets.Remove(SecretName.GitHubToken);
        ado.CommitsPerAnswer = 2;

        await onGitHub.RunAllAsync(["run", "--sprint", "41"]);
        await onAzureDevOps.RunAllAsync(["run", "--sprint", "41"]);

        // The same section, word for word, but for the host's name in the table of what was read: one
        // covered issue, a first commit before the issue was created, 72 hours before the first work-status entry.
        var section = SectionOf(await onAzureDevOps.ReadReportAsync(41));
        await Assert.That(section).Contains("| Azure DevOps | read | read |\n");
        await Assert.That(section.Replace("| Azure DevOps | read | read |\n", "| GitHub | read | read |\n", StringComparison.Ordinal)).IsEqualTo(SectionOf(await onGitHub.ReadReportAsync(41)));
        await Assert.That(section).Contains("| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 |").And.Contains("1 has one, and the median offset is -72.0 hours.");

        // Every commit of both pull requests, each with its author time and never its committer time: the
        // Sunday on which one commit was committed is nowhere.
        await Assert.That((await onAzureDevOps.QueryAsync<(long, string, string)>("SELECT pr_number, sha, authored FROM pull_request_commit WHERE host = 'ado' ORDER BY pr_number, authored")).ToArray()).IsEquivalentTo(new[]
        {
            (7301L, Sha(3), "2026-01-05T18:00:00.000Z"),
            (7301L, Sha(1), "2026-01-06T15:30:00.000Z"),
            (7301L, Sha(2), "2026-01-06T15:45:00.000Z"),
            (7302L, Sha(4), "2026-01-07T16:00:00.000Z"),
        });

        // The second answer was asked for with the token the first one gave.
        await Assert.That(ado.Requests.Where(request => request.Path == FakeAdo.CommitsPath(FirstAttempt)).Select(request => request.Query.GetValueOrDefault("continuationToken", "none"))).IsEquivalentTo(new[] { "none", "2" });

        // Both are the issue's, each with the earliest author time of its own history. The one opened first is
        // the selected one, though it was abandoned and the other was completed.
        await Assert.That((await onAzureDevOps.QueryAsync<(long, string, string, string, long, long)>(
            "SELECT pr_number, opened, commits, earliest_commit, opened_after_delivery, selected FROM first_commit_pr ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[]
        {
            (7301L, "2026-01-06T16:00:00.000Z", "read", "2026-01-05T18:00:00.000Z", 0L, 1L),
            (7302L, "2026-01-07T17:00:00.000Z", "read", "2026-01-07T16:00:00.000Z", 0L, 0L),
        });
    }

    [Test]
    [Arguments("ado")]
    [Arguments("github")]
    public async Task With_both_hosts_the_pull_request_opened_first_gives_the_time_whichever_host_it_is_on_and_two_with_one_number_are_two_pull_requests_of_one_issue(string openedFirst)
    {
        // The defining case's issue, and one pull request on each host, both numbered 7301 and both on a
        // branch that holds the issue's key. One was opened on Tuesday at 10:00 and its commit was written on
        // Monday at noon. The other was opened on Wednesday at 11:00, and its commit was written on Sunday:
        // the earliest author time of all is on the pull request that was opened later.
        await using var pipeline = new PipelineHarness();
        AddDefiningIssueWithoutAHost(pipeline);
        var (github, ado) = (FakeGitHub.For(pipeline), FakeAdo.For(pipeline));
        (DateTimeOffset Opened, DateTimeOffset Authored) OnTheHost(string host) =>
            host == openedFirst ? (Local(2026, 1, 6, 10), Local(2026, 1, 5, 12)) : (Local(2026, 1, 7, 11), Local(2026, 1, 4, 12));
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, OnTheHost("github").Opened).OnBranch("feature/FAKE-1-on-github").Commit(Sha(1), OnTheHost("github").Authored);
        ado.AddPullRequest(FirstAttempt, AdoIdentities.AuthorOne, OnTheHost("ado").Opened).OnBranch("feature/FAKE-1-on-azure-devops").Commit(Sha(2), OnTheHost("ado").Authored);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Two pull requests, one on each host, both the issue's. The one opened first is selected, by its opening and by nothing else.
        await Assert.That((await pipeline.QueryAsync<(string, long, string, long)>("SELECT host, pr_number, earliest_commit, selected FROM first_commit_pr ORDER BY host")).ToArray()).IsEquivalentTo(new[]
        {
            ("ado", 7301L, openedFirst == "ado" ? "2026-01-05T18:00:00.000Z" : "2026-01-04T18:00:00.000Z", openedFirst == "ado" ? 1L : 0L),
            ("github", 7301L, openedFirst == "github" ? "2026-01-05T18:00:00.000Z" : "2026-01-04T18:00:00.000Z", openedFirst == "github" ? 1L : 0L),
        });

        // One issue, counted once, with its two pull requests; its first commit is Monday noon, 72 hours before its first work-status entry.
        await Assert.That((await pipeline.QueryAsync<(long, long, string, double)>("SELECT attributed_pr_count, opened_by_delivery_pr_count, first_commit, offset_days FROM first_commit_issue")).ToArray())
            .IsEquivalentTo(new[] { (2L, 2L, "2026-01-05T18:00:00.000Z", -3d) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, double?, string)>(
            "SELECT population, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count, pair_count, median_offset_hours, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position")).ToArray())
            .IsEquivalentTo(new (string, long, long?, long?, long?, long?, double?, string)[]
            {
                ("delivered", 1, 1, 1, 1, null, null, "complete"),
                ("brief start", 1, 1, 1, 1, 1, -72d, "complete"),
            });

        // Both hosts were read for the evidence, so the section says nothing of a host that was not.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state FROM first_commit_source ORDER BY position")).ToArray()).IsEquivalentTo(new[] { "github: read", "ado: read", "jira development links: read", "jira commit links: read" });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("the median offset is -72.0 hours.").And.DoesNotContain("were not all read");
    }

    [Test]
    public async Task Pull_requests_with_one_number_in_two_repositories_are_two_and_each_has_its_own_commits_and_its_own_issue()
    {
        // Three issues delivered in the sprint, and two repositories on Azure DevOps, each numbering its pull requests on its own.
        await using var pipeline = new PipelineHarness();
        var ado = AddAzureDevOpsAlone(pipeline).AddOtherRepository();
        foreach (var number in new[] { 1, 2, 3 })
        {
            pipeline.Jira.AddIssue($"FAKE-{number}", Local(2026, 1, 5, 9)).AssignedTo(People.One).InSprints(41)
                .Moved(Local(2026, 1, 6, 9), Workflow.Development)
                .Moved(Local(2026, 1, 8, 9), Workflow.Done);
        }

        // Pull request 5 of each repository is the first issue's; the second repository's was opened first.
        // Pull request 6 of the first repository is the second issue's, and 6 of the second is the third's.
        ado.AddPullRequest(5, AdoIdentities.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-1-here").Commit(Sha(51), authored: Local(2026, 1, 6, 10));
        ado.AddPullRequest(5, AdoIdentities.AuthorTwo, Local(2026, 1, 6, 9), FakeAdo.OtherRepository).OnBranch("feature/FAKE-1-there").Commit(Sha(52), authored: Local(2026, 1, 5, 12));
        ado.AddPullRequest(6, AdoIdentities.AuthorOne, Local(2026, 1, 6, 12)).OnBranch("feature/FAKE-2-here").Commit(Sha(61), authored: Local(2026, 1, 6, 10));
        ado.AddPullRequest(6, AdoIdentities.AuthorTwo, Local(2026, 1, 6, 12), FakeAdo.OtherRepository).OnBranch("feature/FAKE-3-there").Commit(Sha(62), authored: Local(2026, 1, 6, 11));

        await pipeline.RunAllAsync(["run", "--sprint", "41"], ["sync"], ["run", "--sprint", "41"]);

        // Four pull requests, each with its own commit and its own issue, also after a second read.
        await Assert.That((await pipeline.QueryAsync<(string, long, string)>("SELECT repository, pr_number, sha FROM pull_request_commit ORDER BY pr_number, repository")).ToArray()).IsEquivalentTo(new[]
        {
            (FakeAdo.OtherRepositoryKey, 5L, Sha(52)), (FakeAdo.RepositoryKey, 5L, Sha(51)), (FakeAdo.OtherRepositoryKey, 6L, Sha(62)), (FakeAdo.RepositoryKey, 6L, Sha(61)),
        });
        await Assert.That((await pipeline.QueryAsync<(string, long, string, string, long)>(
            "SELECT p.repository, p.pr_number, i.issue_key, p.earliest_commit, p.selected FROM first_commit_pr p JOIN issue i ON i.issue_id = p.issue_id ORDER BY p.pr_number, p.repository")).ToArray()).IsEquivalentTo(new[]
        {
            (FakeAdo.OtherRepositoryKey, 5L, "FAKE-1", "2026-01-05T18:00:00.000Z", 1L),
            (FakeAdo.RepositoryKey, 5L, "FAKE-1", "2026-01-06T16:00:00.000Z", 0L),
            (FakeAdo.OtherRepositoryKey, 6L, "FAKE-3", "2026-01-06T17:00:00.000Z", 1L),
            (FakeAdo.RepositoryKey, 6L, "FAKE-2", "2026-01-06T16:00:00.000Z", 1L),
        });

        // The first issue has two pull requests and is one issue: three issues, three with a pull request, three with a first commit time.
        await Assert.That((await pipeline.QueryAsync<(string, long, string)>("SELECT i.issue_key, e.attributed_pr_count, e.first_commit FROM first_commit_issue e JOIN issue i ON i.issue_id = e.issue_id ORDER BY i.issue_key")).ToArray()).IsEquivalentTo(new[]
        {
            ("FAKE-1", 2L, "2026-01-05T18:00:00.000Z"), ("FAKE-2", 1L, "2026-01-06T16:00:00.000Z"), ("FAKE-3", 1L, "2026-01-06T17:00:00.000Z"),
        });
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (long, long?, long?, long?, string)[] { (3, 3, 3, 3, "complete") });
    }

    [Test]
    [Arguments("count")]
    [Arguments("exclude")]
    public async Task Every_Jira_figure_is_what_it_is_without_the_evidence_under_either_treatment_of_brief_visits(string treatment)
    {
        // The same store twice: once with Azure DevOps and no evidence, once with the evidence turned on.
        await using var withoutEvidence = new PipelineHarness();
        await using var withEvidence = new PipelineHarness();
        foreach (var pipeline in new[] { withoutEvidence, withEvidence })
        {
            AddDefiningCaseOnAzureDevOps(pipeline);
            pipeline.Secrets.Remove(SecretName.GitHubToken);
            pipeline.Config["briefVisitTreatment"] = new JsonObject { ["timeInStatus"] = treatment, ["cycleTime"] = treatment };
        }

        withoutEvidence.Config.Remove("firstCommitEvidence");

        await withoutEvidence.RunAllAsync(["run", "--sprint", "41"]);
        await withEvidence.RunAllAsync(["run", "--sprint", "41"]);

        // Every metric view there was before the evidence prints the same rows, and the report is the same but for the new section.
        string[] existing = [.. MetricViews.All.Except(MetricViews.OfTheFirstCommitEvidence).Order(StringComparer.Ordinal).Select(view => $"SELECT * FROM {view};")];
        var figures = await HarnessSteps.QueryAsync(withoutEvidence, existing);
        await Assert.That(await HarnessSteps.QueryAsync(withEvidence, existing)).IsEqualTo(figures);

        // The comparison is of figures that are there: the sprint's delivery, and its pull request rows.
        await Assert.That(figures).Contains("| Fake Sprint 41 |").And.Contains("| merge |");
        var report = await withEvidence.ReadReportAsync(41);
        await Assert.That(SectionOf(report)).Contains("the median offset is -72.0 hours.");
        await Assert.That(report.Replace("\n" + SectionOf(report), "", StringComparison.Ordinal)).IsEqualTo(await withoutEvidence.ReadReportAsync(41));

        // Without the setting nothing of the evidence was asked of Azure DevOps or stored.
        await Assert.That(withoutEvidence.Jira.Handler.Requests.Where(request => request.Path.EndsWith("/commits", StringComparison.Ordinal))).IsEmpty();
        await Assert.That((await withoutEvidence.QueryAsync<(long, long, long)>("SELECT (SELECT COUNT(*) FROM pull_request_issue_key), (SELECT COUNT(*) FROM pull_request_commit), (SELECT COUNT(*) FROM pull_request WHERE commits <> 'not read')")).ToArray())
            .IsEquivalentTo(new[] { (0L, 0L, 0L) });
    }

    [Test]
    public async Task No_issue_key_pull_request_number_commit_branch_or_title_is_in_the_report_in_what_query_prints_or_on_the_console()
    {
        // The defining case on Azure DevOps, and a third pull request that has the issue's key in its title alone.
        await using var pipeline = new PipelineHarness();
        var ado = AddDefiningCaseOnAzureDevOps(pipeline);
        pipeline.Secrets.Remove(SecretName.GitHubToken);
        ado.AddPullRequest(7303, AdoIdentities.AuthorThree, Local(2026, 1, 8, 9)).Titled("FAKE-1: synthetic follow-up").Commit(Sha(5), authored: Local(2026, 1, 8, 8))
            .FileComment(AdoIdentities.Reviewer, Local(2026, 1, 8, 10));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var ran = pipeline.Out.ToString().Replace(pipeline.Directory, "", StringComparison.Ordinal);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);

        // The scan reads what the evidence is in: the store holds the key and the commits, and the report and the view the section.
        var files = await pipeline.ReadAllFilesAsync();
        var report = files[Path.Combine("reports", "sprint-41.md")];
        await Assert.That(files["store.db"]).Contains("FAKE-1").And.Contains(Sha(3)).And.Contains(Sha(5));
        await Assert.That(report).Contains(Heading);
        await Assert.That(queried).Contains("| brief start |");
        await Assert.That((await pipeline.QueryAsync<long>("SELECT attributed_pr_count FROM first_commit_issue")).ToArray()).IsEquivalentTo(new[] { 3L });

        // What may be stored and never shown: the issue's key, the pull requests' numbers, the commits.
        string[] notShown = ["FAKE-", "7301", "7302", "7303", .. ado.Shas];
        var shown = new[] { (Where: "the report", Text: report), (Where: "query", Text: queried), (Where: "standard output", Text: ran), (Where: "standard error", Text: pipeline.Error.ToString()) };
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();

        // What may not be written anywhere, the store included: a branch name, as the host gives it or
        // without its prefix, a title, whoever wrote or committed a commit, its comment, an identity.
        string[] forbidden = [.. ado.ForbiddenText, .. pipeline.Jira.ForbiddenText];
        await Assert.That(forbidden).Contains("refs/heads/feature/FAKE-1-first-attempt").And.Contains("feature/FAKE-1-first-attempt").And.Contains("FAKE-1: synthetic follow-up")
            .And.Contains(FakeAdoCommit.AuthorName).And.Contains(FakeAdoCommit.CommitterEmail).And.Contains(ado.PullRequests[0].Commits[0].Comment);
        var written = files.Select(file => (Where: file.Key, Text: file.Value)).Concat(shown);
        await Assert.That((from place in written from text in forbidden where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
    }

    [Test]
    public async Task Collected_from_a_start_date_Azure_DevOps_is_read_in_part_for_a_sprint_that_began_before_it_and_the_pair_is_of_the_first_pull_request_collected()
    {
        // Owner decision D124. Pull requests are collected from Thursday 8 January: the abandoned first
        // attempt was closed on Wednesday the 7th and is not collected. The other was completed on Thursday and is.
        await using var pipeline = new PipelineHarness();
        var ado = AddDefiningCaseOnAzureDevOps(pipeline);
        pipeline.Secrets.Remove(SecretName.GitHubToken);
        pipeline.Config["ado"]!["collectFrom"] = "2026-01-08";

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The host was read, and sprint 41 began before the start date: the row is partial. The pair is still
        // given, from the pull request that was collected: its first commit, on Wednesday at 10:00, is 26
        // hours before the first entry into a work status.
        await Assert.That(ado.CommitsAskedFor).IsEquivalentTo(new[] { Merged });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT source || ': ' || state || ', from ' || collect_from FROM first_commit_source WHERE source = 'ado'")).ToArray()).IsEquivalentTo(new[] { "ado: read, from 2026-01-08T00:00:00.000Z" });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, double?, string)>(
            "SELECT population, issue_count, attributed_issue_count, pair_count, median_offset_hours, coverage FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position")).ToArray())
            .IsEquivalentTo(new (string, long, long?, long?, double?, string)[] { ("delivered", 1, 1, null, null, "partial"), ("brief start", 1, 1, 1, -26d, "partial") });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("1 has one, and the median offset is -26.0 hours.");
        await Assert.That(section).Contains("- The sources of this evidence were not all read for this sprint: ").And.Contains("An issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n");

        // The table of what was read names the host and the start date, in Azure DevOps's own terms: its date bounds the closing.
        await Assert.That(section).Contains("| Azure DevOps | read from a start date | read from a start date |\n").And.Contains(
            "- Azure DevOps is read from a start date: its pull requests are collected from a start date (collectFrom), and one closed before it is not collected. "
            + "That counts against a sprint that began before the date, and against the issues delivered between sprints in every sprint's report: no sprint that began after the date says of them that their pull requests are all in the store.\n");
    }
}
