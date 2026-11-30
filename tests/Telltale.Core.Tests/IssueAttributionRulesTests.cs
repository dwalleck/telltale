using Telltale.Core.Configuration;
using Telltale.Core.Derive;
using Telltale.Core.Storage;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Core.Tests;

/// <summary>
/// Which pull requests are an issue's when Jira's development links are among the routes (first-commit
/// start, ticket 03; GLOSSARY: Issue; owner decisions D119 and D121), one case each: a link stands for its
/// issue's key, routes that agree are one attribution, routes that disagree are none, and a link outside the
/// configured repositories is why an issue has no pull request that is read. Issues 1 and 2 are FAKE-1 and
/// FAKE-2, both delivered on Friday 9 January 2026 at 15:00. Everything is invented.
/// </summary>
public class IssueAttributionRulesTests
{
    private const string Repository = "fake-org/fake-sample";
    private const string Removed = "fake-org/fake-removed";

    private static readonly DateTimeOffset Updated = Local(2026, 1, 9, 15);
    private static readonly DateTimeOffset Delivered = Local(2026, 1, 9, 15);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Repositories = new Dictionary<string, IReadOnlyList<string>> { [PullRequestHosts.GitHub] = [Repository] };

    private static RawIssue Issue(string id, string key, DateTimeOffset? updated = null) => new()
    {
        IssueId = id,
        IssueTypeId = "800001",
        Created = Local(2026, 1, 6, 9),
        StatusId = "600008",
        ResolutionId = null,
        StoryPoints = null,
        AssigneeHash = null,
        Updated = updated ?? Updated,
        SprintIds = "",
        IssueKey = key,
    };

    private static RawPullRequest PullRequest(long number, string repository = Repository) => new()
    {
        Host = PullRequestHosts.GitHub,
        Repository = repository,
        Number = number,
        Opened = Local(2026, 1, 6, 10),
        Merged = null,
        Closed = null,
        Updated = Local(2026, 1, 6, 10),
        AuthorHash = null,
        Commits = PullRequestCommitStates.Read,
    };

    private static RawPullRequestIssueKey Key(long number, string route, string key) => new(PullRequestHosts.GitHub, Repository, number, route, key);

    private static RawPullRequestLink Link(string issueId, long number, string repository = Repository) => new(issueId, PullRequestHosts.GitHub, repository, number);

    private static RawIssueLinkRead Read(string issueId, bool outsideScope = false, string state = LinkReadStates.Read, DateTimeOffset? issueUpdated = null) =>
        new(issueId, state, issueUpdated ?? Updated, outsideScope);

    /// <summary>The evidence of issues 1 and 2 over the given raw rows, each as its attributed pull requests' numbers and its reason, and every attributed pull request.</summary>
    private static (IReadOnlyList<string> Issues, IReadOnlyList<FirstCommitPullRequest> PullRequests) EvidenceOf(RawData rows)
    {
        var raw = rows with { Issues = [Issue("1", "FAKE-1"), Issue("2", "FAKE-2")] };
        var (issues, pullRequests) = FirstCommitEvidence.Of(
            raw,
            new FirstCommitEvidenceSettings(new HashSet<string>()),
            Repositories,
            [.. raw.Issues.Select(issue => new FirstCommitEvidence.DeliveredIssue(issue, Delivered, Local(2026, 1, 8, 12)))]);
        return ([.. issues.Select(issue => $"{issue.IssueId}: {string.Join(',', pullRequests.Where(pullRequest => pullRequest.IssueId == issue.IssueId).Select(pullRequest => pullRequest.Number))} {issue.Reason}")], pullRequests);
    }

    private static RawData Rows(IReadOnlyList<RawPullRequest> pullRequests) => new([], [], [], []) { PullRequests = pullRequests };

    [Test]
    public async Task A_link_among_an_issues_development_links_attributes_the_pull_request_it_names_to_that_issue()
    {
        var (issues, pullRequests) = EvidenceOf(Rows([PullRequest(1)]) with { PullRequestLinks = [Link("1", 1)], PullRequestCommits = [new(PullRequestHosts.GitHub, Repository, 1, "5ad0", Local(2026, 1, 5, 12))] });

        await Assert.That(issues).IsEquivalentTo(new[] { "1: 1 ", "2:  no match in readable scope" });
        await Assert.That(pullRequests.Single().Routes).IsEqualTo(new PullRequestRoutes(KeyInBranch: false, KeyInTitle: false, JiraLink: true));
    }

    [Test]
    public async Task Routes_that_name_the_same_issue_are_one_attribution_of_one_pull_request()
    {
        var (issues, pullRequests) = EvidenceOf(Rows([PullRequest(1)]) with
        {
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1"), Key(1, IssueKeyRoutes.Title, "FAKE-1")],
            PullRequestLinks = [Link("1", 1)],
        });

        await Assert.That(issues[0]).StartsWith("1: 1 ");
        await Assert.That(pullRequests.Single().Routes).IsEqualTo(new PullRequestRoutes(KeyInBranch: true, KeyInTitle: true, JiraLink: true));
    }

    [Test]
    public async Task A_link_from_another_issue_than_the_key_found_names_or_links_from_two_issues_leave_the_pull_request_with_neither()
    {
        // Pull request 1: its branch names FAKE-1 and Jira lists it for FAKE-2. Pull request 2: Jira lists it for both.
        var branchAgainstLink = EvidenceOf(Rows([PullRequest(1)]) with { PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1")], PullRequestLinks = [Link("2", 1)] });
        var twoLinks = EvidenceOf(Rows([PullRequest(2)]) with { PullRequestLinks = [Link("1", 2), Link("2", 2)] });

        await Assert.That(branchAgainstLink.Issues).IsEquivalentTo(new[] { "1:  conflicting attribution", "2:  conflicting attribution" });
        await Assert.That(twoLinks.Issues).IsEquivalentTo(new[] { "1:  conflicting attribution", "2:  conflicting attribution" });
        await Assert.That(branchAgainstLink.PullRequests.Concat(twoLinks.PullRequests)).IsEmpty();
    }

    [Test]
    public async Task An_issue_that_Jira_lists_a_pull_request_for_outside_the_configured_repositories_has_one_that_is_not_read()
    {
        var (issues, pullRequests) = EvidenceOf(Rows([]) with { IssueLinkReads = [Read("1", outsideScope: true), Read("2")] });

        await Assert.That(issues).IsEquivalentTo(new[] { "1:  outside scope", "2:  no match in readable scope" });
        await Assert.That(pullRequests).IsEmpty();
    }

    [Test]
    public async Task A_stored_link_into_a_repository_that_is_no_longer_configured_is_a_link_outside_what_is_read_and_attributes_nothing()
    {
        // The pull request's row is still in the store, from when its repository was configured.
        var (issues, pullRequests) = EvidenceOf(Rows([PullRequest(1, Removed)]) with { PullRequestLinks = [Link("1", 1, Removed)], IssueLinkReads = [Read("1"), Read("2")] });

        await Assert.That(issues).IsEquivalentTo(new[] { "1:  outside scope", "2:  no match in readable scope" });
        await Assert.That(pullRequests).IsEmpty();
    }

    [Test]
    public async Task A_link_to_a_pull_request_of_a_configured_repository_that_the_store_does_not_hold_is_a_pull_request_whose_history_is_missing()
    {
        // Jira lists pull request 40 of the configured repository for FAKE-1, and the store has no such pull
        // request: it was last active before the host's start date, say. The issue has a pull request, of
        // which neither the opening nor the history is known. That is not an issue without a match, and not
        // a link outside what is read.
        var (issues, pullRequests) = EvidenceOf(Rows([]) with { PullRequestLinks = [Link("1", 40)], IssueLinkReads = [Read("1"), Read("2")] });

        await Assert.That(issues).IsEquivalentTo(new[] { "1:  missing history", "2:  no match in readable scope" });
        await Assert.That(pullRequests).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_the_store_does_not_hold_that_Jira_lists_for_two_issues_is_neither_issues_and_takes_no_first_commit_time_from_either()
    {
        // Owner decision D149, the final review's finding 3. FAKE-1 has pull request 1 of its own, from a branch
        // with its key, with a commit of Monday noon. Jira lists pull request 40 of the configured repository
        // for FAKE-1 and for FAKE-2, and the store does not hold 40. With two keys found for it, it is
        // attributed to neither (owner decision D119), so it can be neither issue's first pull request.
        var notHeld = Rows([PullRequest(1)]) with
        {
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1")],
            PullRequestLinks = [Link("1", 40), Link("2", 40)],
            PullRequestCommits = [new(PullRequestHosts.GitHub, Repository, 1, "5ad0", Local(2026, 1, 5, 12))],
            IssueLinkReads = [Read("1"), Read("2")],
        };

        // FAKE-1 keeps the first commit time of its own pull request; FAKE-2 has nothing else, and its evidence conflicts.
        var (issues, pullRequests) = EvidenceOf(notHeld);
        await Assert.That(issues).IsEquivalentTo(new[] { "1: 1 ", "2:  conflicting attribution" });
        await Assert.That(pullRequests.Single().Selected).IsTrue();

        // Once the store holds 40, the same holds: both keys are found for it.
        var held = EvidenceOf(notHeld with { PullRequests = [PullRequest(1), PullRequest(40)] });
        await Assert.That(held.Issues).IsEquivalentTo(new[] { "1: 1 ", "2:  conflicting attribution" });
    }

    [Test]
    public async Task A_collected_pull_request_never_gives_the_first_commit_time_of_an_issue_that_Jira_lists_another_pull_request_for_which_the_store_does_not_hold()
    {
        // Jira lists pull requests 40 and 1 for FAKE-1. The store holds 1 alone, opened on Tuesday the 6th
        // with a commit of Monday noon. Pull request 40 may have been opened before it: which was the first
        // is not known, so the later one cannot supply the first commit time. It shows work observed by its date.
        var raw = Rows([PullRequest(1)]) with
        {
            Issues = [Issue("1", "FAKE-1"), Issue("2", "FAKE-2")],
            PullRequestLinks = [Link("1", 40), Link("1", 1)],
            PullRequestCommits = [new(PullRequestHosts.GitHub, Repository, 1, "5ad0", Local(2026, 1, 5, 12))],

            // The reads that gave the two links, and no commit for the issue.
            IssueLinkReads = [Read("1")],
            IssueCommitReads = [new RawIssueCommitRead("1", LinkReadStates.Read, Updated)],
        };

        var (issues, pullRequests) = FirstCommitEvidence.Of(
            raw, new FirstCommitEvidenceSettings(new HashSet<string>()), Repositories, [new FirstCommitEvidence.DeliveredIssue(raw.Issues[0], Delivered, Local(2026, 1, 8, 12))]);

        await Assert.That(issues.Single()).IsEqualTo(new FirstCommitIssue("1", Local(2026, 1, 8, 12), 1, 1, null, FirstCommitReasons.MissingHistory, false, null) { WorkObservedBy = Local(2026, 1, 5, 12) });
        await Assert.That(pullRequests.Select(pullRequest => (pullRequest.Number, pullRequest.Selected, pullRequest.EarliestCommit))).IsEquivalentTo(new[] { (1L, false, (DateTimeOffset?)Local(2026, 1, 5, 12)) });
    }

    [Test]
    public async Task Pull_requests_tied_on_the_earliest_opening_whose_histories_agree_are_not_the_first_ones_while_Jira_lists_another_that_the_store_does_not_hold()
    {
        // Owner decision D136. Pull requests 1 and 2 hold FAKE-1's key, were opened at the same moment and
        // both begin with the commit of Monday noon: without more they give the first commit time together,
        // and both are selected. Jira also lists pull request 40 for the issue, which the store does not
        // hold: it may have been opened before them, so neither is the issue's first pull request.
        RawPullRequest[] tied = [PullRequest(1), PullRequest(2)];
        var raw = Rows(tied) with
        {
            Issues = [Issue("1", "FAKE-1"), Issue("2", "FAKE-2")],
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1"), Key(2, IssueKeyRoutes.Branch, "FAKE-1")],
            PullRequestCommits = [new(PullRequestHosts.GitHub, Repository, 1, "5ad0", Local(2026, 1, 5, 12)), new(PullRequestHosts.GitHub, Repository, 2, "5ad0", Local(2026, 1, 5, 12))],
            IssueLinkReads = [Read("1")],
            IssueCommitReads = [new RawIssueCommitRead("1", LinkReadStates.Read, Updated)],
        };
        FirstCommitEvidence.DeliveredIssue[] delivered = [new(raw.Issues[0], Delivered, Local(2026, 1, 8, 12))];

        var withoutTheLink = FirstCommitEvidence.Of(raw, new FirstCommitEvidenceSettings(new HashSet<string>()), Repositories, delivered);
        var withTheLink = FirstCommitEvidence.Of(raw with { PullRequestLinks = [Link("1", 40)] }, new FirstCommitEvidenceSettings(new HashSet<string>()), Repositories, delivered);

        // Without the link the tie gives the time once and both are the first pull request.
        await Assert.That((withoutTheLink.Issues.Single().FirstCommit, withoutTheLink.Issues.Single().Reason)).IsEqualTo(((DateTimeOffset?)Local(2026, 1, 5, 12), (string?)null));
        await Assert.That(withoutTheLink.PullRequests.Select(pullRequest => (pullRequest.Number, pullRequest.Selected))).IsEquivalentTo(new[] { (1L, true), (2L, true) });

        // With it the issue has no first commit time, and neither row is selected: both keep what they give,
        // and the time they share is the date by which work was observed.
        await Assert.That(withTheLink.Issues.Single()).IsEqualTo(new FirstCommitIssue("1", Local(2026, 1, 8, 12), 2, 2, null, FirstCommitReasons.MissingHistory, false, null) { WorkObservedBy = Local(2026, 1, 5, 12) });
        await Assert.That(withTheLink.PullRequests.Select(pullRequest => (pullRequest.Number, pullRequest.Selected, pullRequest.EarliestCommit)))
            .IsEquivalentTo(new[] { (1L, false, (DateTimeOffset?)Local(2026, 1, 5, 12)), (2L, false, (DateTimeOffset?)Local(2026, 1, 5, 12)) });
    }

    /// <summary>The routes that name issues 1 and 2 over the given raw rows, each as the issue's ID and the route, and whether what Jira lists is held for each.</summary>
    private static (IReadOnlyList<string> Routes, IReadOnlyList<string> NotHeld) FoundFor(RawData rows)
    {
        var raw = rows with { Issues = rows.Issues.Count > 0 ? rows.Issues : [Issue("1", "FAKE-1"), Issue("2", "FAKE-2")] };
        var evidence = FirstCommitEvidence.WithCandidatesOf(
            raw,
            new FirstCommitEvidenceSettings(new HashSet<string>()),
            Repositories,
            [.. raw.Issues.Select(issue => new FirstCommitEvidence.DeliveredIssue(issue, Delivered, Local(2026, 1, 8, 12)))]);
        return (
            [.. evidence.IssueRoutes.Select(route => $"{route.IssueId}: {route.Route}")],
            [.. evidence.Issues.Select(issue => $"{issue.IssueId}: pull requests {(issue.LinksNotHeld ? "not held" : "held")}, commits {(issue.CommitsNotHeld ? "not held" : "held")}")]);
    }

    [Test]
    public async Task A_route_names_an_issue_once_however_many_pull_requests_it_names_it_for_and_each_route_for_itself()
    {
        // Pull requests 1 and 2 have FAKE-1's key in the branch name; 2 has it in the title as well, and Jira lists 2 for the issue.
        var (routes, _) = FoundFor(Rows([PullRequest(1), PullRequest(2)]) with
        {
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1"), Key(2, IssueKeyRoutes.Branch, "FAKE-1"), Key(2, IssueKeyRoutes.Title, "FAKE-1")],
            PullRequestLinks = [Link("1", 2)],
        });

        await Assert.That(routes).IsEquivalentTo(new[] { "1: branch", "1: title", "1: jira link" });
    }

    [Test]
    public async Task A_route_names_an_issue_also_when_the_pull_request_is_attributed_to_neither_of_two_issues_or_is_not_in_the_store()
    {
        // Pull request 1 has FAKE-1's key in the branch name and FAKE-2's in the title: it is neither's, and
        // each route still names its issue. Jira lists pull request 40 for FAKE-2, which the store does not hold.
        var (routes, _) = FoundFor(Rows([PullRequest(1)]) with
        {
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1"), Key(1, IssueKeyRoutes.Title, "FAKE-2")],
            PullRequestLinks = [Link("2", 40)],
        });

        await Assert.That(routes).IsEquivalentTo(new[] { "1: branch", "2: title", "2: jira link" });
    }

    [Test]
    public async Task No_route_names_an_issue_for_a_pull_request_outside_the_configured_repositories_or_through_a_key_that_is_no_stored_issues()
    {
        // Jira lists a pull request outside the configured repositories for FAKE-1 (nothing of it is kept),
        // and one of a repository that is no longer configured for FAKE-2. A pull request of that removed
        // repository has FAKE-1's key in its branch name. Pull request 1 has the key of an issue the store
        // does not hold.
        var (routes, _) = FoundFor(Rows([PullRequest(1), PullRequest(2, Removed)]) with
        {
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-999"), new(PullRequestHosts.GitHub, Removed, 2, IssueKeyRoutes.Branch, "FAKE-1")],
            PullRequestLinks = [Link("2", 2, Removed)],
            IssueLinkReads = [Read("1", outsideScope: true), Read("2")],
        });

        await Assert.That(routes).IsEmpty();
    }

    [Test]
    public async Task A_key_that_two_stored_issues_share_names_neither_by_any_route_as_it_attributes_to_neither()
    {
        // Two stored issues hold the key FAKE-1. Pull request 1 has that key in its branch name, and Jira
        // lists pull request 2 for the first of the two. Which issue the key means is not known, so neither
        // pull request is attributed, and neither route names an issue: an issue is never named by a route
        // and without a match at once.
        var raw = Rows([PullRequest(1), PullRequest(2)]) with
        {
            Issues = [Issue("1", "FAKE-1"), Issue("2", "FAKE-1")],
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1")],
            PullRequestLinks = [Link("1", 2)],
            IssueLinkReads = [Read("1"), Read("2")],
        };

        var evidence = FirstCommitEvidence.WithCandidatesOf(
            raw,
            new FirstCommitEvidenceSettings(new HashSet<string>()),
            Repositories,
            [.. raw.Issues.Select(issue => new FirstCommitEvidence.DeliveredIssue(issue, Delivered, Local(2026, 1, 8, 12)))]);

        await Assert.That(evidence.PullRequests).IsEmpty();
        await Assert.That(evidence.Issues.Select(issue => $"{issue.IssueId}: {issue.Reason}")).IsEquivalentTo(new[] { "1: no match in readable scope", "2: no match in readable scope" });
        await Assert.That(evidence.IssueRoutes).IsEmpty();
    }

    [Test]
    public async Task What_Jira_lists_is_held_for_an_issue_only_when_it_was_read_for_the_issue_as_it_is_now_and_each_kind_is_judged_for_itself()
    {
        // FAKE-1: both kinds read as the issue is now. FAKE-2: its pull requests could not be read, and its
        // commits were read before the issue last changed. FAKE-3: never asked about either.
        var earlier = Updated.AddDays(-1);
        var (_, notHeld) = FoundFor(Rows([]) with
        {
            Issues = [Issue("1", "FAKE-1"), Issue("2", "FAKE-2"), Issue("3", "FAKE-3")],
            IssueLinkReads = [Read("1"), Read("2", state: LinkReadStates.Failed)],
            IssueCommitReads = [new RawIssueCommitRead("1", LinkReadStates.Read, Updated), new RawIssueCommitRead("2", LinkReadStates.Read, earlier)],
        });

        await Assert.That(notHeld).IsEquivalentTo(new[]
        {
            "1: pull requests held, commits held",
            "2: pull requests not held, commits not held",
            "3: pull requests not held, commits not held",
        });

        // The kinds are apart: one can be held and the other not, either way round.
        var (_, apart) = FoundFor(Rows([]) with
        {
            IssueLinkReads = [Read("1"), Read("2", state: LinkReadStates.Failed)],
            IssueCommitReads = [new RawIssueCommitRead("1", LinkReadStates.Failed, Updated), new RawIssueCommitRead("2", LinkReadStates.Read, Updated)],
        });
        await Assert.That(apart).IsEquivalentTo(new[] { "1: pull requests held, commits not held", "2: pull requests not held, commits held" });
    }

    [Test]
    public async Task Conflicting_evidence_says_more_than_a_link_outside_what_is_read_and_an_attributed_pull_request_is_kept_beside_either()
    {
        // FAKE-1 is named in a conflict (pull request 1) and has a link outside the configured repositories.
        // FAKE-2 has an attributed pull request (3) beside both of those.
        var (issues, pullRequests) = EvidenceOf(Rows([PullRequest(1), PullRequest(3)]) with
        {
            PullRequestIssueKeys = [Key(1, IssueKeyRoutes.Branch, "FAKE-1"), Key(1, IssueKeyRoutes.Title, "FAKE-2"), Key(3, IssueKeyRoutes.Title, "FAKE-2")],
            IssueLinkReads = [Read("1", outsideScope: true), Read("2", outsideScope: true)],
            PullRequestCommits = [new(PullRequestHosts.GitHub, Repository, 3, "5ad0", Local(2026, 1, 5, 12))],
        });

        await Assert.That(issues).IsEquivalentTo(new[] { "1:  conflicting attribution", "2: 3 " });
        await Assert.That(pullRequests.Select(pullRequest => pullRequest.Number)).IsEquivalentTo(new[] { 3L });
    }

    [Test]
    public async Task Jiras_development_links_are_a_source_after_the_hosts_that_was_never_read_until_a_read_of_them_is_stored()
    {
        var raw = new RawData([Issue("1", "FAKE-1")], [], [], []);

        await Assert.That(FirstCommitEvidence.Sources(raw, Repositories).Select(source => $"{source.Position} {source.Source}: {source.State}"))
            .IsEquivalentTo(new[] { "1 github: not read", "2 jira development links: not read", "3 jira commit links: not read" });
    }

    [Test]
    [Arguments("every issue's links are held as the issue is now", "read")]
    [Arguments("the last read stopped", "failed read")]
    [Arguments("an issue was never asked about", "partial")]
    [Arguments("an issue's links could not be read", "partial")]
    [Arguments("an issue changed since its links were read", "partial")]
    [Arguments("a backfill fetched the issues again", "partial")]
    public async Task Jiras_development_links_are_read_only_while_the_store_holds_every_issues_links_as_the_issue_is_now(string when, string state)
    {
        var later = Updated.AddHours(1);
        var raw = new RawData([Issue("1", "FAKE-1"), Issue("2", "FAKE-2", when == "an issue changed since its links were read" ? later : null)], [], [], [])
        {
            DevelopmentLinkSource = new RawDevelopmentLinkSource(when == "the last read stopped" ? LinkReadStates.Failed : LinkReadStates.Read, "synthetic scope"),
            IssueLinkReads = when switch
            {
                "an issue was never asked about" => [Read("1")],
                "an issue's links could not be read" => [Read("1"), Read("2", state: LinkReadStates.Failed)],
                "a backfill fetched the issues again" => [Read("1"), new RawIssueLinkRead("2", LinkReadStates.Read, IssueUpdated: null, PullRequestOutsideScope: false)],
                _ => [Read("1"), Read("2")],
            },
        };

        await Assert.That(FirstCommitEvidence.Sources(raw, Repositories).Single(source => source.Source == FirstCommitSources.JiraDevelopmentLinks).State).IsEqualTo(state);
    }
}
