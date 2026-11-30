using Telltale.Core.Configuration;
using Telltale.Core.Derive;
using Telltale.Core.Storage;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Core.Tests;

/// <summary>
/// The rules of the first-commit evidence (GLOSSARY: First attributed PR commit; owner decision D119), one
/// case each: which pull requests are an issue's, which of them is the first, and why an issue has no first
/// commit time. The issue is delivered on Friday 9 January 2026 at 15:00 and first entered a work status on
/// Thursday at noon. Everything is invented.
/// </summary>
public class FirstCommitEvidenceRulesTests
{
    private const string Repository = "fake-org/fake-sample";

    private static readonly DateTimeOffset Created = Local(2026, 1, 6, 9);
    private static readonly DateTimeOffset FirstWorkEntry = Local(2026, 1, 8, 12);
    private static readonly DateTimeOffset Delivered = Local(2026, 1, 9, 15);

    private static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> Repositories = new Dictionary<string, IReadOnlyList<string>> { [PullRequestHosts.GitHub] = [Repository] };

    private static RawIssue Issue(string id, string key, string typeId = "800001") => new()
    {
        IssueId = id,
        IssueTypeId = typeId,
        Created = Created,
        StatusId = "600008",
        ResolutionId = null,
        StoryPoints = null,
        AssigneeHash = null,
        Updated = Delivered,
        SprintIds = "",
        IssueKey = key,
    };

    private static RawPullRequest PullRequest(long number, DateTimeOffset opened, string commits = PullRequestCommitStates.Read, string repository = Repository) => new()
    {
        Host = PullRequestHosts.GitHub,
        Repository = repository,
        Number = number,
        Opened = opened,
        Merged = null,
        Closed = null,
        Updated = opened,
        AuthorHash = null,
        Commits = commits,
    };

    private static RawPullRequestIssueKey Key(long number, string key, string repository = Repository) => new(PullRequestHosts.GitHub, repository, number, IssueKeyRoutes.Branch, key);

    private static RawPullRequestCommit Commit(long number, int sha, DateTimeOffset? authored) => new(PullRequestHosts.GitHub, Repository, number, sha.ToString("x40", System.Globalization.CultureInfo.InvariantCulture), authored);

    /// <summary>The evidence of issue 1 (FAKE-1), delivered, over the given pull requests, keys and commits; issue 2 (FAKE-2) is stored beside it.</summary>
    private static (FirstCommitIssue Issue, IReadOnlyList<FirstCommitPullRequest> PullRequests) EvidenceOf(
        IReadOnlyList<RawPullRequest> pullRequests, IReadOnlyList<RawPullRequestIssueKey> keys, IReadOnlyList<RawPullRequestCommit> commits, DateTimeOffset? firstWorkEntry = null)
    {
        // What Jira lists for both issues was read and is held as each issue is now: no pull request and no
        // commit, so nothing names an issue through a link and nothing was to be looked for by a commit.
        RawIssue[] stored = [Issue("1", "FAKE-1"), Issue("2", "FAKE-2")];
        var raw = new RawData(stored, [], [], [])
        {
            PullRequests = pullRequests,
            PullRequestIssueKeys = keys,
            PullRequestCommits = commits,
            IssueLinkReads = [.. stored.Select(issue => new RawIssueLinkRead(issue.IssueId, LinkReadStates.Read, issue.Updated, PullRequestOutsideScope: false))],
            IssueCommitReads = [.. stored.Select(issue => new RawIssueCommitRead(issue.IssueId, LinkReadStates.Read, issue.Updated))],
        };
        var (issues, evidence) = FirstCommitEvidence.Of(
            raw,
            new FirstCommitEvidenceSettings(new HashSet<string>()),
            Repositories,
            [new FirstCommitEvidence.DeliveredIssue(raw.Issues[0], Delivered, firstWorkEntry ?? FirstWorkEntry)]);
        return (issues.Single(), evidence);
    }

    [Test]
    public async Task An_issue_with_no_attributed_pull_request_has_no_match()
    {
        var (issue, pullRequests) = EvidenceOf([PullRequest(1, Local(2026, 1, 6, 10))], [], [Commit(1, 1, Local(2026, 1, 5, 12))]);

        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 0, 0, null, FirstCommitReasons.NoMatch, false, null));
        await Assert.That(pullRequests).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_for_which_two_different_keys_were_found_is_attributed_to_neither_issue()
    {
        // Also when only one of the keys names a stored issue (owner decision D119).
        var both = EvidenceOf([PullRequest(1, Local(2026, 1, 6, 10))], [Key(1, "FAKE-1"), Key(1, "FAKE-2")], [Commit(1, 1, Local(2026, 1, 5, 12))]);
        var oneUnknown = EvidenceOf([PullRequest(1, Local(2026, 1, 6, 10))], [Key(1, "FAKE-1"), Key(1, "FAKE-999")], [Commit(1, 1, Local(2026, 1, 5, 12))]);

        // The issue is one its evidence conflicts about, not one without any pull request (ticket 03).
        await Assert.That(both.Issue.Reason).IsEqualTo(FirstCommitReasons.ConflictingAttribution);
        await Assert.That(oneUnknown.Issue.Reason).IsEqualTo(FirstCommitReasons.ConflictingAttribution);
        await Assert.That(both.PullRequests.Concat(oneUnknown.PullRequests)).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_of_another_issue_or_of_a_repository_that_is_not_configured_is_not_the_issues()
    {
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10)), PullRequest(2, Local(2026, 1, 6, 10), repository: "fake-org/fake-removed")],
            [Key(1, "FAKE-2"), Key(2, "FAKE-1", "fake-org/fake-removed")],
            []);

        await Assert.That(issue.AttributedPullRequests).IsEqualTo(0);
        await Assert.That(pullRequests).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_opened_at_the_very_moment_of_delivery_can_give_the_first_commit_time_and_one_opened_after_it_cannot()
    {
        var atDelivery = EvidenceOf([PullRequest(1, Delivered)], [Key(1, "FAKE-1")], [Commit(1, 1, Local(2026, 1, 7, 12))]);
        var after = EvidenceOf([PullRequest(1, Delivered.AddSeconds(1))], [Key(1, "FAKE-1")], [Commit(1, 1, Local(2026, 1, 7, 12))]);

        await Assert.That(atDelivery.Issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 1, 1, Local(2026, 1, 7, 12), null, false, -1d));
        await Assert.That(atDelivery.PullRequests.Select(pullRequest => (pullRequest.OpenedAfterDelivery, pullRequest.Selected))).IsEquivalentTo(new[] { (false, true) });

        // The one opened after the delivery is kept as evidence, with its own earliest commit, and is never selected, though its commit is older than the delivery.
        await Assert.That(after.Issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 1, 0, null, FirstCommitReasons.PostDeliveryOnly, false, null));
        await Assert.That(after.PullRequests.Select(pullRequest => (pullRequest.OpenedAfterDelivery, pullRequest.Selected, pullRequest.EarliestCommit))).IsEquivalentTo(new[] { (true, false, (DateTimeOffset?)Local(2026, 1, 7, 12)) });
    }

    [Test]
    public async Task The_first_pull_request_is_the_one_opened_first_whatever_its_number_and_whichever_has_the_older_commit()
    {
        // Number 9 was opened first. Number 3, opened later, has the older commit and the lower number.
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(3, Local(2026, 1, 7, 11)), PullRequest(9, Local(2026, 1, 6, 10))],
            [Key(3, "FAKE-1"), Key(9, "FAKE-1")],
            [Commit(3, 1, Local(2026, 1, 2, 12)), Commit(9, 2, Local(2026, 1, 5, 12)), Commit(9, 3, Local(2026, 1, 6, 9))]);

        await Assert.That(issue.FirstCommit).IsEqualTo(Local(2026, 1, 5, 12));
        await Assert.That(issue.CommitPredatesCreation).IsTrue();
        await Assert.That(issue.OffsetDays).IsEqualTo(-3d);
        await Assert.That(pullRequests.Where(pullRequest => pullRequest.Selected).Select(pullRequest => pullRequest.Number)).IsEquivalentTo(new[] { 9L });
    }

    [Test]
    public async Task Two_pull_requests_opened_at_the_same_earliest_moment_whose_earliest_commits_differ_give_no_first_commit_time_and_neither_is_selected()
    {
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10)), PullRequest(2, Local(2026, 1, 6, 10)), PullRequest(3, Local(2026, 1, 7, 10))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1"), Key(3, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 5, 12)), Commit(2, 2, Local(2026, 1, 5, 13)), Commit(3, 3, Local(2026, 1, 7, 9))]);

        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 3, 3, null, FirstCommitReasons.AmbiguousFirstPullRequest, false, null));
        await Assert.That(pullRequests.Where(pullRequest => pullRequest.Selected)).IsEmpty();
    }

    [Test]
    [Arguments(PullRequestCommitStates.Truncated)]
    [Arguments(PullRequestCommitStates.Failed)]
    [Arguments(PullRequestCommitStates.NotRead)]
    public async Task A_first_pull_request_whose_history_is_not_whole_gives_no_first_commit_time_and_a_later_one_does_not_stand_in_for_it(string commits)
    {
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10), commits), PullRequest(2, Local(2026, 1, 7, 11))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 5, 12)), Commit(2, 2, Local(2026, 1, 7, 10))]);

        // The later one's earliest commit is the moment by which work was observed, and nothing more (ticket 04).
        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 2, 2, null, FirstCommitReasons.MissingHistory, false, null) { WorkObservedBy = Local(2026, 1, 7, 10) });

        // The later one keeps its evidence. The first one's stored commits are not taken for its earliest.
        await Assert.That(pullRequests.Select(pullRequest => (pullRequest.Number, pullRequest.Selected, pullRequest.EarliestCommit)))
            .IsEquivalentTo(new[] { (1L, true, (DateTimeOffset?)null), (2L, false, Local(2026, 1, 7, 10)) });
    }

    [Test]
    public async Task Pull_requests_opened_at_the_same_earliest_moment_whose_histories_give_the_same_earliest_time_give_it_once_and_are_all_selected()
    {
        // Numbers 1 and 2 are tied and both hold the commit of Monday noon; each has a later commit of its
        // own. Number 3 was opened later and has an older commit, which changes nothing.
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10)), PullRequest(2, Local(2026, 1, 6, 10)), PullRequest(3, Local(2026, 1, 7, 10))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1"), Key(3, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 5, 12)), Commit(1, 2, Local(2026, 1, 6, 9)), Commit(2, 1, Local(2026, 1, 5, 12)), Commit(2, 3, Local(2026, 1, 7, 9)), Commit(3, 4, Local(2026, 1, 2, 12))]);

        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 3, 3, Local(2026, 1, 5, 12), null, true, -3d));
        await Assert.That(pullRequests.Where(pullRequest => pullRequest.Selected).Select(pullRequest => pullRequest.Number)).IsEquivalentTo(new[] { 1L, 2L });
    }

    [Test]
    public async Task Pull_requests_opened_at_the_same_earliest_moment_of_which_none_gives_a_time_leave_the_first_pull_request_ambiguous()
    {
        // Both tied histories are truncated: they agree on nothing. A later pull request with a whole history
        // does not make the issue one whose work was observed by a date: its first pull request is not known.
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10), PullRequestCommitStates.Truncated), PullRequest(2, Local(2026, 1, 6, 10), PullRequestCommitStates.Truncated), PullRequest(3, Local(2026, 1, 7, 10))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1"), Key(3, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 5, 12)), Commit(2, 1, Local(2026, 1, 5, 12)), Commit(3, 4, Local(2026, 1, 7, 9))]);

        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 3, 3, null, FirstCommitReasons.AmbiguousFirstPullRequest, false, null));
        await Assert.That(pullRequests.Where(pullRequest => pullRequest.Selected)).IsEmpty();
    }

    [Test]
    public async Task Work_is_observed_by_the_earliest_time_a_whole_history_gives_among_the_later_pull_requests_opened_by_the_delivery()
    {
        // The first pull request's history is truncated. Of the later ones, number 2 gives Wednesday 10:00
        // and number 3 Tuesday noon. Number 4's history is truncated too, and number 5 was opened after the
        // delivery: the older commits those two hold are not taken.
        var (issue, _) = EvidenceOf(
            [
                PullRequest(1, Local(2026, 1, 6, 10), PullRequestCommitStates.Truncated),
                PullRequest(2, Local(2026, 1, 7, 11)),
                PullRequest(3, Local(2026, 1, 8, 11)),
                PullRequest(4, Local(2026, 1, 8, 12), PullRequestCommitStates.Truncated),
                PullRequest(5, Delivered.AddHours(1)),
            ],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1"), Key(3, "FAKE-1"), Key(4, "FAKE-1"), Key(5, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 5, 12)), Commit(2, 2, Local(2026, 1, 7, 10)), Commit(3, 3, Local(2026, 1, 6, 12)), Commit(3, 4, Local(2026, 1, 8, 9)), Commit(4, 5, Local(2026, 1, 1, 12)), Commit(5, 6, Local(2026, 1, 2, 12))]);

        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 5, 4, null, FirstCommitReasons.MissingHistory, false, null) { WorkObservedBy = Local(2026, 1, 6, 12) });
    }

    [Test]
    [Arguments(0, true)]
    [Arguments(1, false)]
    public async Task A_later_history_shows_work_observed_by_its_earliest_commit_only_when_that_is_not_after_the_delivery(int secondsAfterDelivery, bool observed)
    {
        var earliest = Delivered.AddSeconds(secondsAfterDelivery);
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10), PullRequestCommitStates.Failed), PullRequest(2, Local(2026, 1, 7, 11))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1")],
            [Commit(2, 2, earliest)]);

        // After the delivery the time stays the pull request's own evidence and says nothing of the issue.
        await Assert.That(issue.WorkObservedBy).IsEqualTo(observed ? earliest : null);
        await Assert.That(pullRequests.Single(pullRequest => pullRequest.Number == 2).EarliestCommit).IsEqualTo(earliest);
    }

    [Test]
    public async Task A_later_history_with_a_commit_that_has_no_author_time_does_not_show_work_observed_by_its_other_commits()
    {
        // Owner decision D127 holds for the later pull request as for the first: its history was read whole,
        // one commit was written on Monday at noon and another has no author time, so it gives no earliest time.
        var (issue, pullRequests) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10), PullRequestCommitStates.Truncated), PullRequest(2, Local(2026, 1, 7, 11))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 5, 12)), Commit(2, 2, Local(2026, 1, 5, 12)), Commit(2, 3, null)]);

        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 2, 2, null, FirstCommitReasons.MissingHistory, false, null));
        await Assert.That(issue.WorkObservedBy).IsNull();
        await Assert.That(pullRequests.Single(pullRequest => pullRequest.Number == 2).EarliestCommit).IsNull();
    }

    [Test]
    public async Task An_issue_whose_first_pull_request_gives_the_first_commit_time_has_no_date_by_which_work_was_observed()
    {
        var (issue, _) = EvidenceOf(
            [PullRequest(1, Local(2026, 1, 6, 10)), PullRequest(2, Local(2026, 1, 7, 11))],
            [Key(1, "FAKE-1"), Key(2, "FAKE-1")],
            [Commit(1, 1, Local(2026, 1, 6, 9)), Commit(2, 2, Local(2026, 1, 5, 12))]);

        // The later pull request's older commit is its own evidence: it is neither the first commit time nor a date by which work was observed.
        await Assert.That(issue).IsEqualTo(new FirstCommitIssue("1", FirstWorkEntry, 2, 2, Local(2026, 1, 6, 9), null, false, -2.125d));
        await Assert.That(issue.WorkObservedBy).IsNull();
    }

    [Test]
    public async Task A_history_read_whole_that_lists_no_commit_has_no_usable_date()
    {
        var (issue, _) = EvidenceOf([PullRequest(1, Local(2026, 1, 6, 10))], [Key(1, "FAKE-1")], []);

        await Assert.That(issue.Reason).IsEqualTo(FirstCommitReasons.UnusableDate);
        await Assert.That(issue.FirstCommit).IsNull();
    }

    [Test]
    public async Task An_issue_that_never_entered_a_work_status_keeps_its_first_commit_time_and_has_no_offset()
    {
        var raw = new RawData([Issue("1", "FAKE-1")], [], [], [])
        {
            PullRequests = [PullRequest(1, Local(2026, 1, 6, 10))],
            PullRequestIssueKeys = [Key(1, "FAKE-1")],
            PullRequestCommits = [Commit(1, 1, Local(2026, 1, 7, 12))],
        };

        // What Jira lists for the issue was read and is held as the issue is now: no pull request and no commit.
        raw = raw with
        {
            IssueLinkReads = [new RawIssueLinkRead("1", LinkReadStates.Read, raw.Issues[0].Updated, PullRequestOutsideScope: false)],
            IssueCommitReads = [new RawIssueCommitRead("1", LinkReadStates.Read, raw.Issues[0].Updated)],
        };

        var (issues, _) = FirstCommitEvidence.Of(raw, new FirstCommitEvidenceSettings(new HashSet<string>()), Repositories, [new FirstCommitEvidence.DeliveredIssue(raw.Issues[0], Delivered, FirstWorkEntry: null)]);

        await Assert.That(issues.Single()).IsEqualTo(new FirstCommitIssue("1", null, 1, 1, Local(2026, 1, 7, 12), null, false, null));
    }

    [Test]
    public async Task A_first_commit_at_or_after_the_first_work_status_entry_has_an_offset_of_zero_or_more()
    {
        var same = EvidenceOf([PullRequest(1, Local(2026, 1, 8, 13))], [Key(1, "FAKE-1")], [Commit(1, 1, FirstWorkEntry)]);
        var later = EvidenceOf([PullRequest(1, Local(2026, 1, 8, 19))], [Key(1, "FAKE-1")], [Commit(1, 1, FirstWorkEntry.AddHours(6))]);

        await Assert.That(same.Issue.OffsetDays).IsEqualTo(0d);
        await Assert.That(later.Issue.OffsetDays).IsEqualTo(0.25d);
    }
}
