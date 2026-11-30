using Telltale.Core.Configuration;
using Telltale.Core.Derive;
using Telltale.Core.Storage;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Core.Tests;

/// <summary>
/// What a commit Jira lists for an issue establishes when it is found in a pull request's history
/// (first-commit start, ticket 06; GLOSSARY: Issue; the spec's "Shared SHA"), one case each: which pull
/// requests are candidates, what the search came to, and which reason an issue without a pull request has
/// when it has a candidate. Issues 1 and 2 are FAKE-1 and FAKE-2, both delivered on Friday 9 January 2026 at
/// 15:00. Everything is invented.
/// </summary>
public class SharedCommitCandidateRulesTests
{
    private const string Repository = "fake-org/fake-sample";
    private const string Removed = "fake-org/fake-removed";
    private const string Linked = "5ad000000000000000000000000000000000000a";
    private const string Other = "5ad000000000000000000000000000000000000b";

    private static readonly DateTimeOffset Updated = Local(2026, 1, 9, 15);
    private static readonly DateTimeOffset Delivered = Local(2026, 1, 9, 15);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Repositories = new Dictionary<string, IReadOnlyList<string>> { [PullRequestHosts.GitHub] = [Repository] };

    private static RawIssue Issue(string id, string key) => new()
    {
        IssueId = id,
        IssueTypeId = "800001",
        Created = Local(2026, 1, 6, 9),
        StatusId = "600008",
        ResolutionId = null,
        StoryPoints = null,
        AssigneeHash = null,
        Updated = Updated,
        SprintIds = "",
        IssueKey = key,
    };

    private static RawPullRequest PullRequest(long number, string commits = PullRequestCommitStates.Read, string repository = Repository) => new()
    {
        Host = PullRequestHosts.GitHub,
        Repository = repository,
        Number = number,
        Opened = Local(2026, 1, 6, 10),
        Merged = null,
        Closed = null,
        Updated = Local(2026, 1, 6, 10),
        AuthorHash = null,
        Commits = commits,
    };

    private static RawPullRequestCommit Commit(long number, string sha, string repository = Repository) => new(PullRequestHosts.GitHub, repository, number, sha, Local(2026, 1, 5, 12));

    private static RawIssueCommitRead Read(string issueId, string state = LinkReadStates.Read, DateTimeOffset? issueUpdated = null) => new(issueId, state, issueUpdated ?? Updated);

    /// <summary>
    /// The evidence of FAKE-1 over the given raw rows, as its candidates' numbers, each marked when its row
    /// says it is the issue's own, how many candidates and how many of its own the issue's row counts, what
    /// the search came to and its reason. Jira lists the commit <see cref="Linked"/>
    /// for it unless the rows say otherwise; FAKE-2 is stored beside it.
    /// </summary>
    private static string EvidenceOf(RawData rows)
    {
        var raw = rows with { Issues = [Issue("1", "FAKE-1"), Issue("2", "FAKE-2")] };
        IReadOnlyList<FirstCommitEvidence.DeliveredIssue> delivered = [new(raw.Issues[0], Delivered, Local(2026, 1, 8, 12))];
        var settings = new FirstCommitEvidenceSettings(new HashSet<string>());
        var (issues, _, candidates) = FirstCommitEvidence.WithCandidatesOf(raw, settings, Repositories, delivered);
        var issue = issues.Single();
        var found = candidates.OrderBy(candidate => candidate.Number).Select(candidate => candidate.Attributed ? $"{candidate.Number} (its own)" : $"{candidate.Number}");
        return $"candidates {string.Join(',', found)}; {issue.CandidatePullRequests} counted, {issue.CorroboratingPullRequests} its own; {issue.CandidateLookup ?? "no lookup"}; {issue.Reason ?? "no reason"}";
    }

    /// <summary>What the store holds of GitHub after a read that ended with the evidence on, went through the configured repository and had no start date.</summary>
    private static readonly RawPullRequestHost HostReadWhole =
        new(PullRequestHosts.GitHub, PullRequestHostStates.Read, PullRequestRosterStates.NotConfigured) { Repositories = [Repository], IssueKeysRead = true };

    private static RawData Rows(params RawPullRequest[] pullRequests) => new([], [], [], [])
    {
        PullRequests = pullRequests,
        PullRequestHosts = [HostReadWhole],
        CommitLinks = [new RawCommitLink("1", Linked)],
        IssueCommitReads = [Read("1")],
    };

    [Test]
    public async Task A_pull_request_of_a_repository_that_is_no_longer_configured_is_no_candidate()
    {
        // The commit is in a pull request of a repository taken out of the configuration, and in no other.
        var evidence = EvidenceOf(Rows(PullRequest(1, repository: Removed), PullRequest(2)) with { PullRequestCommits = [Commit(1, Linked, Removed), Commit(2, Other)] });

        await Assert.That(evidence).IsEqualTo("candidates ; 0 counted, 0 its own; no candidate; no match in readable scope");
    }

    [Test]
    [Arguments(PullRequestCommitStates.Truncated)]
    [Arguments(PullRequestCommitStates.Failed)]
    [Arguments(PullRequestCommitStates.NotRead)]
    public async Task A_commit_found_in_no_history_is_not_said_to_be_in_none_while_a_stored_history_is_not_whole(string state)
    {
        var evidence = EvidenceOf(Rows(PullRequest(1), PullRequest(2, state)) with { PullRequestCommits = [Commit(1, Other)] });

        await Assert.That(evidence).IsEqualTo("candidates ; 0 counted, 0 its own; incomplete; no match in readable scope");
    }

    [Test]
    [Arguments("the host's last read failed")]
    [Arguments("the host was never read")]
    [Arguments("a configured repository was not among those the last read went through")]
    [Arguments("the host was last read without the evidence turned on")]
    [Arguments("the host's pull requests are collected from a start date")]
    public async Task A_commit_found_in_no_history_is_not_said_to_be_in_none_while_the_store_does_not_hold_every_pull_request_of_a_host(string why)
    {
        // Every history the store holds is whole and none has the commit. A start date counts whenever
        // the issue was delivered: this one was delivered a week after the date.
        RawPullRequestHost[] hosts = why switch
        {
            "the host's last read failed" => [HostReadWhole with { State = PullRequestHostStates.Failed }],
            "the host was never read" => [],
            "a configured repository was not among those the last read went through" => [HostReadWhole with { Repositories = [Removed] }],
            "the host was last read without the evidence turned on" => [HostReadWhole with { IssueKeysRead = false }],
            _ => [HostReadWhole with { CollectFrom = Local(2026, 1, 2, 0) }],
        };

        var evidence = EvidenceOf(Rows(PullRequest(1)) with { PullRequestCommits = [Commit(1, Other)], PullRequestHosts = hosts });

        await Assert.That(evidence).IsEqualTo("candidates ; 0 counted, 0 its own; incomplete; no match in readable scope");
    }

    [Test]
    public async Task A_commit_listed_by_a_history_that_cannot_be_shown_to_be_whole_is_found_all_the_same()
    {
        // The history is truncated: what it lists, it holds. Another history was never read.
        var evidence = EvidenceOf(Rows(PullRequest(1, PullRequestCommitStates.Truncated), PullRequest(2, PullRequestCommitStates.NotRead)) with { PullRequestCommits = [Commit(1, Linked)] });

        await Assert.That(evidence).IsEqualTo("candidates 1; 1 counted, 0 its own; single candidate; candidate only");
    }

    [Test]
    [Arguments("its read failed")]
    [Arguments("it changed since they were read")]
    [Arguments("they were never read")]
    public async Task An_issue_whose_commits_are_not_held_as_it_is_now_has_a_lookup_that_is_not_complete_also_when_the_store_holds_no_commit_for_it(string why)
    {
        var rows = Rows(PullRequest(1)) with
        {
            PullRequestCommits = [Commit(1, Other)],
            CommitLinks = [],
            IssueCommitReads = why switch
            {
                "its read failed" => [Read("1", LinkReadStates.Failed)],
                "it changed since they were read" => [Read("1", issueUpdated: Updated.AddDays(-1))],
                _ => [],
            },
        };

        await Assert.That(EvidenceOf(rows)).IsEqualTo("candidates ; 0 counted, 0 its own; incomplete; no match in readable scope");
    }

    [Test]
    public async Task An_issue_whose_commits_were_read_and_are_none_has_no_lookup()
    {
        var evidence = EvidenceOf(Rows(PullRequest(1)) with { PullRequestCommits = [Commit(1, Linked)], CommitLinks = [] });

        await Assert.That(evidence).IsEqualTo("candidates ; 0 counted, 0 its own; no lookup; no match in readable scope");
    }

    [Test]
    public async Task A_commit_Jira_lists_for_another_issue_makes_no_candidate_for_this_one()
    {
        var evidence = EvidenceOf(Rows(PullRequest(1)) with { PullRequestCommits = [Commit(1, Linked)], CommitLinks = [new RawCommitLink("2", Linked)], IssueCommitReads = [Read("1"), Read("2")] });

        await Assert.That(evidence).IsEqualTo("candidates ; 0 counted, 0 its own; no lookup; no match in readable scope");
    }

    [Test]
    public async Task A_pull_request_that_names_the_issue_and_another_says_more_than_a_candidate_and_a_candidate_more_than_a_link_outside_what_is_read()
    {
        // Pull request 1 holds the commit. Pull request 2's branch names FAKE-1 and its title FAKE-2.
        var candidate = Rows(PullRequest(1), PullRequest(2)) with { PullRequestCommits = [Commit(1, Linked)] };
        var conflicting = candidate with
        {
            PullRequestIssueKeys = [new(PullRequestHosts.GitHub, Repository, 2, IssueKeyRoutes.Branch, "FAKE-1"), new(PullRequestHosts.GitHub, Repository, 2, IssueKeyRoutes.Title, "FAKE-2")],
        };
        var outside = candidate with { IssueLinkReads = [new RawIssueLinkRead("1", LinkReadStates.Read, Updated, PullRequestOutsideScope: true)] };

        // The read of an issue's pull request links says nothing of its commits: with that one failed, the candidate is found all the same (owner decision D142).
        var linksFailed = candidate with { IssueLinkReads = [new RawIssueLinkRead("1", LinkReadStates.Failed, Updated, PullRequestOutsideScope: false)] };

        await Assert.That(EvidenceOf(conflicting)).IsEqualTo("candidates 1; 1 counted, 0 its own; single candidate; conflicting attribution");
        await Assert.That(EvidenceOf(outside)).IsEqualTo("candidates 1; 1 counted, 0 its own; single candidate; candidate only");
        await Assert.That(EvidenceOf(linksFailed)).IsEqualTo("candidates 1; 1 counted, 0 its own; single candidate; candidate only");
    }

    [Test]
    public async Task A_candidate_does_not_stand_in_for_a_pull_request_Jira_lists_that_the_store_does_not_hold()
    {
        // Owner decision D136: Jira lists pull request 40 for the issue, which the store does not hold.
        // Pull request 1 holds the commit Jira lists. The issue's reason is the one that says what is missing.
        var evidence = EvidenceOf(Rows(PullRequest(1)) with { PullRequestCommits = [Commit(1, Linked)], PullRequestLinks = [new RawPullRequestLink("1", PullRequestHosts.GitHub, Repository, 40)] });

        await Assert.That(evidence).IsEqualTo("candidates 1; 1 counted, 0 its own; single candidate; missing history");
    }

    [Test]
    public async Task Two_of_the_issues_own_pull_requests_and_one_other_that_hold_the_commit_are_three_candidates_of_which_two_agree_with_a_key()
    {
        var rows = Rows(PullRequest(1), PullRequest(2), PullRequest(3)) with
        {
            PullRequestCommits = [Commit(1, Linked), Commit(2, Linked), Commit(3, Linked)],
            PullRequestIssueKeys = [new(PullRequestHosts.GitHub, Repository, 1, IssueKeyRoutes.Branch, "FAKE-1"), new(PullRequestHosts.GitHub, Repository, 2, IssueKeyRoutes.Title, "FAKE-1")],
        };

        // Tied on the earliest opening with the same earliest author time, the issue's two give its first commit time: it has no reason.
        await Assert.That(EvidenceOf(rows)).IsEqualTo("candidates 1 (its own),2 (its own),3; 3 counted, 2 its own; multiple candidates; no reason");
    }

    [Test]
    [Arguments("every issue's commits are held as the issue is now", "read")]
    [Arguments("the last read of the commits failed", "failed read")]
    [Arguments("the store was written before commits were read", "not read")]
    [Arguments("an issue was never asked about its commits", "partial")]
    [Arguments("an issue's commits could not be read", "partial")]
    [Arguments("an issue changed since its commits were read", "partial")]
    [Arguments("a backfill fetched the issues again", "partial")]
    public async Task The_commits_Jira_lists_are_a_source_of_their_own_whose_state_is_what_their_own_reads_came_to_whatever_became_of_the_pull_request_links(string when, string state)
    {
        // Owner decision D142. The read of the pull request links failed as a source and for both issues: none of that is the commits' state.
        var later = Updated.AddHours(1);
        var raw = new RawData([Issue("1", "FAKE-1"), Issue("2", "FAKE-2") with { Updated = when == "an issue changed since its commits were read" ? later : Updated }], [], [], [])
        {
            DevelopmentLinkSource = new RawDevelopmentLinkSource(LinkReadStates.Failed, "synthetic scope")
            {
                Commits = when switch
                {
                    "the last read of the commits failed" => LinkReadStates.Failed,
                    "the store was written before commits were read" => LinkReadStates.NotRead,
                    _ => LinkReadStates.Read,
                },
            },
            IssueLinkReads = [new RawIssueLinkRead("1", LinkReadStates.Failed, Updated, PullRequestOutsideScope: false), new RawIssueLinkRead("2", LinkReadStates.Failed, Updated, PullRequestOutsideScope: false)],
            IssueCommitReads = when switch
            {
                "an issue was never asked about its commits" => [Read("1")],
                "an issue's commits could not be read" => [Read("1"), Read("2", LinkReadStates.Failed)],
                "a backfill fetched the issues again" => [Read("1"), new RawIssueCommitRead("2", LinkReadStates.Read, IssueUpdated: null)],
                _ => [Read("1"), Read("2")],
            },
        };

        var sources = FirstCommitEvidence.Sources(raw, Repositories).Select(source => $"{source.Position} {source.Source}: {source.State}").ToList();

        await Assert.That(sources).IsEquivalentTo(new[] { "1 github: not read", "2 jira development links: failed read", $"3 jira commit links: {state}" });
    }
}
