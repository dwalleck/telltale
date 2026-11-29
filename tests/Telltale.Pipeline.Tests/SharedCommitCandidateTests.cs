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

    /// <summary>The head of the section's third table: what became of the commits Jira lists for the issues delivered in the sprint.</summary>
    private const string CandidatesTableHead =
        "| Commits Jira lists for the issues delivered in this sprint | In one pull request | In several pull requests | In none | Search not complete | In a pull request of the issue |\n"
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
    }
}
