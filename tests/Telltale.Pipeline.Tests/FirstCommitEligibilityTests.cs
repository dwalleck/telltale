using System.Net;
using System.Text.RegularExpressions;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// Evidence that is incomplete or not eligible stays out of the comparison (first-commit start, ticket 04;
/// GLOSSARY: First attributed PR commit; the spec's "Evidence versus selection", "Date quality" and
/// "Chronology"): which pull request is the first, what a tie on the earliest opening gives, what a first
/// history that gives no time leaves, and what is done with a first commit time after the delivery. Each
/// outcome is read from the sprint report and from the metric view. The issue is the defining case's
/// (<see cref="AddDefiningIssue"/>): created on Tuesday 6 January 2026 at 09:00, in Development on Thursday
/// at noon for twenty seconds, delivered on Friday at 15:00. The synthetic host is <see cref="FakeGitHub"/>.
/// </summary>
public class FirstCommitEligibilityTests
{
    /// <summary>Every row of the view for sprint 41, the populations in the report's order.</summary>
    private const string Coverage =
        """
        SELECT population, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count,
               commit_predates_creation_issue_count, commit_after_delivery_issue_count, work_observed_issue_count,
               pair_count, median_offset_hours, coverage
        FROM first_commit_evidence_per_sprint
        WHERE sprint_id = '41'
        ORDER BY population_position
        """;

    /// <summary>The two counts of this ticket and the pairs, as the owner asks for them with the <c>query</c> command.</summary>
    private const string OwnerQuery =
        "SELECT population, commit_after_delivery_issue_count, work_observed_issue_count, pair_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position;";

    private const string OwnerQueryHead = "| population | commit_after_delivery_issue_count | work_observed_issue_count | pair_count |\n| --- | --- | --- | --- |\n";

    /// <summary>What derive keeps of the one issue: its first commit time, why it has none, the two flags, the weaker date and the offset in hours.</summary>
    private const string TheIssue =
        "SELECT first_commit, reason, commit_predates_creation, commit_after_delivery, work_observed_by, offset_days * 24 FROM first_commit_issue";

    /// <summary>The section's first table, of the issues delivered in the sprint: its head and its rows.</summary>
    private static string TableOf(string section)
    {
        var start = section.IndexOf("| Delivered in this sprint", StringComparison.Ordinal);
        return section[start..section.IndexOf("\n\n", start, StringComparison.Ordinal)];
    }

    /// <summary>
    /// Every figure in hours the section prints, as it prints it: empty when it gives no offset. It reads the
    /// figure and not the sentence around it, which is not this ticket's.
    /// </summary>
    private static string[] HoursGivenIn(string section) => [.. Regex.Matches(section, @"-?\d+\.\d hours").Select(match => match.Value)];

    private const string TableHead =
        "| Delivered in this sprint | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |\n"
        + "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n";

    /// <summary>The first attempt of the defining case without its commits: opened on Tuesday at 10:00 from a branch with the issue's key.</summary>
    private static FakePullRequest AddFirstAttempt(FakeGitHub github) =>
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-first-attempt");

    /// <summary>The merged pull request of the defining case: opened on Wednesday at 11:00, one commit written that day at 10:00, merged on Thursday at 17:00.</summary>
    private static FakePullRequest AddMerged(FakeGitHub github) =>
        github.AddPullRequest(Merged, Accounts.AuthorTwo, Local(2026, 1, 7, 11)).OnBranch("feature/FAKE-1-second-attempt")
            .Commit(Sha(4), authored: Local(2026, 1, 7, 10))
            .Merged(Local(2026, 1, 8, 17));

    /// <summary>The rows of the view and of the table when the one issue has its pull requests, a first commit time before its creation and a pair with the given offset.</summary>
    private static (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[] PairedAt(double hours, long predatesCreation) =>
    [
        ("delivered", 1, 1, 1, 1, predatesCreation, 0, 0, null, null, "complete"),
        ("brief start", 1, 1, 1, 1, predatesCreation, 0, 0, 1, hours, "complete"),
    ];

    [Test]
    [Arguments("still open")]
    [Arguments("closed without a merge")]
    [Arguments("merged before the delivery")]
    [Arguments("merged after the delivery")]
    public async Task The_pull_request_opened_first_gives_the_first_commit_time_whatever_became_of_it(string fate)
    {
        // The first attempt is opened on Tuesday with a commit written on Monday at noon. The other pull
        // request is opened on Wednesday and merged on Thursday, before the delivery on Friday.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        var first = AddFirstAttempt(github).Commit(Sha(3), authored: Local(2026, 1, 5, 12));
        _ = fate switch
        {
            "still open" => first,
            "closed without a merge" => first.Closed(Local(2026, 1, 7, 16)),
            "merged before the delivery" => first.Merged(Local(2026, 1, 9, 10)),
            "merged after the delivery" => first.Merged(Local(2026, 1, 12, 10)),
            _ => throw new ArgumentOutOfRangeException(nameof(fate)),
        };
        AddMerged(github);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(long, string, string?, long)>(ThePullRequests)).ToArray()).IsEquivalentTo(new (long, string, string?, long)[]
        {
            (7301, "read", "2026-01-05T18:00:00.000Z", 1),
            (7302, "read", "2026-01-07T16:00:00.000Z", 0),
        });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(PairedAt(-72d, predatesCreation: 1));
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n");
        await Assert.That(HoursGivenIn(section)).IsEquivalentTo(new[] { "-72.0 hours" });
    }

    [Test]
    public async Task A_pull_request_opened_at_the_very_moment_of_the_delivery_gives_the_first_commit_time()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, DefiningDelivery).OnBranch("feature/FAKE-1-work").Commit(Sha(3), authored: Local(2026, 1, 5, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(long, long, long)>("SELECT pr_number, opened_after_delivery, selected FROM first_commit_pr")).ToArray()).IsEquivalentTo(new[] { (7301L, 0L, 1L) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(PairedAt(-72d, predatesCreation: 1));
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n");
        await Assert.That(HoursGivenIn(section)).IsEquivalentTo(new[] { "-72.0 hours" });
    }

    [Test]
    public async Task A_pull_request_opened_after_the_delivery_is_kept_and_never_gives_the_first_commit_time_though_its_commit_is_older_than_the_delivery()
    {
        // Opened a second after the delivery, with a commit written on Monday at noon, four days before it.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, DefiningDelivery.AddSeconds(1)).OnBranch("feature/FAKE-1-work").Commit(Sha(3), authored: Local(2026, 1, 5, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Its evidence is kept, flagged as opened after the delivery, and it is not the first pull request.
        await Assert.That((await pipeline.QueryAsync<(long, string?, long, long)>("SELECT pr_number, earliest_commit, opened_after_delivery, selected FROM first_commit_pr")).ToArray())
            .IsEquivalentTo(new (long, string?, long, long)[] { (7301, "2026-01-05T18:00:00.000Z", 1, 0) });

        // The issue has a pull request and none opened by the delivery: no first commit time, no pair, and
        // no date by which work was observed either.
        await Assert.That((await pipeline.QueryAsync<(string?, string?, long, long, string?, double?)>(TheIssue)).ToArray())
            .IsEquivalentTo(new (string?, string?, long, long, string?, double?)[] { (null, "post-delivery PR only", 0, 0, null, null) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 0, 0, 0, 0, 0, null, null, "complete"),
            ("brief start", 1, 1, 0, 0, 0, 0, 0, 0, null, "complete"),
        });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 0 | 0 | 0 | 0 | 0 |");
        await Assert.That(HoursGivenIn(section)).IsEmpty();
    }

    [Test]
    public async Task A_pull_request_opened_after_the_delivery_with_an_older_commit_does_not_replace_the_one_opened_by_it()
    {
        // The merged pull request is opened on Wednesday with a commit of that morning. Another is opened
        // on Saturday, after the delivery, and holds a commit written on Monday at noon.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddMerged(github);
        github.AddPullRequest(7303, Accounts.AuthorOne, Local(2026, 1, 10, 10)).OnBranch("feature/FAKE-1-follow-up").Commit(Sha(3), authored: Local(2026, 1, 5, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The first commit time is Wednesday at 10:00, 26 hours before the first work-status entry and
        // after the issue was created: Monday's commit is evidence of its own pull request only.
        await Assert.That((await pipeline.QueryAsync<(long, string?, long, long)>("SELECT pr_number, earliest_commit, opened_after_delivery, selected FROM first_commit_pr ORDER BY pr_number")).ToArray()).IsEquivalentTo(new (long, string?, long, long)[]
        {
            (7302, "2026-01-07T16:00:00.000Z", 0, 1),
            (7303, "2026-01-05T18:00:00.000Z", 1, 0),
        });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(PairedAt(-26d, predatesCreation: 0));
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n");
        await Assert.That(HoursGivenIn(section)).IsEquivalentTo(new[] { "-26.0 hours" });
    }

    [Test]
    [Arguments("truncated", "truncated", "missing history")]
    [Arguments("refused", "failed", "missing history")]
    [Arguments("with a commit that has no author time", "read", "unusable date")]
    public async Task A_first_history_that_gives_no_time_leaves_the_issue_counted_without_a_pair_and_the_later_pull_request_shows_work_observed_by_its_date(string history, string stored, string reason)
    {
        // The defining case, but for the history of the abandoned first attempt. Its commit of Monday noon is
        // the earliest the issue has, and the tool cannot rely on it in any of the three cases.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        var first = AddFirstAttempt(github);
        switch (history)
        {
            case "truncated":
                // 251 commits, of which GitHub lists 250 (owner decision D126): the Monday commit is the one it does not give.
                foreach (var index in Enumerable.Range(0, FakeGitHub.MostCommitsListed))
                {
                    first.Commit(Sha(1000 + index), authored: Local(2026, 1, 6, 9, 30));
                }

                first.Commit(Sha(3), authored: Local(2026, 1, 5, 12));
                break;
            case "refused":
                first.Commit(Sha(3), authored: Local(2026, 1, 5, 12));
                pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(FirstAttempt), _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.NotFound));
                break;
            default:
                // Owner decision D127: no minimum is taken over the commits that have an author time.
                first.Commit(Sha(3), authored: Local(2026, 1, 5, 12)).Commit(Sha(2), authored: null, committed: Local(2026, 1, 6, 9, 45));
                break;
        }

        first.Closed(Local(2026, 1, 7, 16));
        AddMerged(github);

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        // Both pull requests are the issue's and both keep what they give. The first attempt is still the
        // first pull request, and the merged one does not take its place.
        await Assert.That((await pipeline.QueryAsync<(long, string, string?, long)>("SELECT pr_number, commits, earliest_commit, selected FROM first_commit_pr ORDER BY pr_number")).ToArray()).IsEquivalentTo(new (long, string, string?, long)[]
        {
            (7301, stored, null, 1),
            (7302, "read", "2026-01-07T16:00:00.000Z", 0),
        });

        // The issue has no first commit time, and so no offset: the merged pull request's Wednesday commit
        // is the date by which work was observed, not a start 26 hours before the first work-status entry.
        await Assert.That((await pipeline.QueryAsync<(string?, string?, long, long, string?, double?)>(TheIssue)).ToArray())
            .IsEquivalentTo(new (string?, string?, long, long, string?, double?)[] { (null, reason, 0, 0, "2026-01-07T16:00:00.000Z", null) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 0, 0, 0, 1, null, null, "complete"),
            ("brief start", 1, 1, 1, 0, 0, 0, 1, 0, null, "complete"),
        });

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 1 | 0 | 0 | 0 | 1 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 0 | 0 | 0 | 1 |");
        await Assert.That(HoursGivenIn(section)).IsEmpty();
        await Assert.That(section).Contains(
            "- Work observed by a known date: the issue has no first commit time for want of a history or of a usable date (the columns \"History missing\" and \"No usable date\" of the fifth and the sixth table), "
            + "and the commit history of another pull request of the issue, opened by the delivery, gives an earliest author time that is not after the delivery: "
            + "another than its first pull request or, where Jira lists for it alone a pull request that the store does not hold, any that the store holds. "
            + "That time says work existed by then. It is not the first commit time, and such an issue is in no offset.\n");

        // The fifth table has the issue under the column the note names for it.
        await Assert.That(section).Contains(reason == "unusable date"
            ? "| All issues | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1 |\n"
            : "| All issues | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 1 | 0 |\n");

        // The owner's query gives the same counts, and no date of the issue.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, OwnerQuery)).IsEqualTo(OwnerQueryHead + "| delivered | 0 | 1 | NULL |\n| brief start | 0 | 1 | 0 |\n");
    }

    /// <summary>The pull requests of the issue as derive keeps them: number, state of the history, earliest author time, and whether it is the first.</summary>
    private const string ThePullRequests = "SELECT pr_number, commits, earliest_commit, selected FROM first_commit_pr ORDER BY pr_number";

    /// <summary>What the section says of which pull request gives the first commit time, and of a tie.</summary>
    private const string WhichOneGivesTheTime =
        " Of those opened by the moment the issue was delivered, the one opened first gives the first commit time: the earliest author time in its commit history, whether it was merged or closed without a merge since, or is still open. "
        + "A pull request opened later never replaces it, and several opened at the same earliest moment give the time only when the history of every one of them gives an earliest author time and it is the same moment: "
        + "otherwise the issue has no first commit time, since none of them is chosen over another.\n";

    [Test]
    public async Task Pull_requests_tied_on_the_earliest_opening_whose_whole_histories_agree_give_the_first_commit_time_once()
    {
        // Two pull requests opened at the same moment on Tuesday, as two branches cut from one commit are:
        // both histories hold the commit written on Monday at noon, and each has a later commit of its own.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddFirstAttempt(github).Commit(Sha(1), authored: Local(2026, 1, 6, 9, 30)).Commit(Sha(3), authored: Local(2026, 1, 5, 12));
        github.AddPullRequest(Merged, Accounts.AuthorTwo, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-second-attempt")
            .Commit(Sha(3), authored: Local(2026, 1, 5, 12))
            .Commit(Sha(4), authored: Local(2026, 1, 7, 10), pushed: Local(2026, 1, 7, 10, 30));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both are the first pull request, and the issue is counted once: one first commit time, one pair,
        // 72 hours before the first entry into a work status.
        await Assert.That((await pipeline.QueryAsync<(long, string, string?, long)>(ThePullRequests)).ToArray()).IsEquivalentTo(new (long, string, string?, long)[]
        {
            (7301, "read", "2026-01-05T18:00:00.000Z", 1),
            (7302, "read", "2026-01-05T18:00:00.000Z", 1),
        });
        await Assert.That((await pipeline.QueryAsync<(string?, string?, long, long, string?, double?)>(TheIssue)).ToArray())
            .IsEquivalentTo(new (string?, string?, long, long, string?, double?)[] { ("2026-01-05T18:00:00.000Z", null, 1, 0, null, -72d) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 1, 1, 0, 0, null, null, "complete"),
            ("brief start", 1, 1, 1, 1, 1, 0, 0, 1, -72d, "complete"),
        });

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 | 0 | 0 |");
        await Assert.That(HoursGivenIn(section)).IsEquivalentTo(new[] { "-72.0 hours" });
        await Assert.That(section).Contains(WhichOneGivesTheTime);
    }

    [Test]
    [Arguments("the lower number has the later commit")]
    [Arguments("the lower number has the earlier commit")]
    [Arguments("the history of one is truncated")]
    [Arguments("the history of one was refused")]
    [Arguments("a commit of one has no author time")]
    public async Task Pull_requests_tied_on_the_earliest_opening_that_do_not_all_give_the_same_time_leave_the_first_pull_request_ambiguous(string how)
    {
        // Two pull requests opened at the same moment on Tuesday. The second always has one commit, written
        // on Monday at noon. The first has the same earliest time only by a history the tool cannot rely
        // on, or has another one.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        var first = AddFirstAttempt(github);
        var second = github.AddPullRequest(Merged, Accounts.AuthorTwo, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-second-attempt");
        var (stored, earliest) = ("read", (string?)null);
        switch (how)
        {
            case "the lower number has the later commit":
                first.Commit(Sha(1), authored: Local(2026, 1, 6, 9, 30));
                earliest = "2026-01-06T15:30:00.000Z";
                break;
            case "the lower number has the earlier commit":
                first.Commit(Sha(1), authored: Local(2026, 1, 4, 12));
                earliest = "2026-01-04T18:00:00.000Z";
                break;
            case "the history of one is truncated":
                foreach (var index in Enumerable.Range(0, FakeGitHub.MostCommitsListed))
                {
                    first.Commit(Sha(1000 + index), authored: Local(2026, 1, 5, 12));
                }

                stored = "truncated";
                break;
            case "the history of one was refused":
                first.Commit(Sha(3), authored: Local(2026, 1, 5, 12));
                pipeline.Jira.Handler.Override(HttpMethod.Get, FakeGitHub.CommitsPath(FirstAttempt), _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.NotFound));
                stored = "failed";
                break;
            default:
                first.Commit(Sha(3), authored: Local(2026, 1, 5, 12)).Commit(Sha(2), authored: null, committed: Local(2026, 1, 6, 9, 45));
                break;
        }

        second.Commit(Sha(5), authored: Local(2026, 1, 5, 12));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(0);

        // Neither is chosen: not the one with the lower number, not the one with the earlier commit, not
        // the one whose history could be read. Both keep what they give.
        await Assert.That((await pipeline.QueryAsync<(long, string, string?, long)>(ThePullRequests)).ToArray()).IsEquivalentTo(new (long, string, string?, long)[]
        {
            (7301, stored, earliest, 0),
            (7302, "read", "2026-01-05T18:00:00.000Z", 0),
        });

        // The issue has pull requests opened by the delivery, no first commit time and no pair, and work is
        // not said to be observed by a date: that is for a first pull request that is known.
        await Assert.That((await pipeline.QueryAsync<(string?, string?, long, long, string?, double?)>(TheIssue)).ToArray())
            .IsEquivalentTo(new (string?, string?, long, long, string?, double?)[] { (null, "first PR ambiguous", 0, 0, null, null) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 0, 0, 0, 0, null, null, "complete"),
            ("brief start", 1, 1, 1, 0, 0, 0, 0, 0, null, "complete"),
        });

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 1 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 0 | 0 | 0 | 0 |");
        await Assert.That(HoursGivenIn(section)).IsEmpty();
    }

    [Test]
    public async Task A_first_commit_time_after_the_delivery_is_kept_and_counted_as_such_and_is_in_no_pair()
    {
        // The one pull request is opened on Tuesday, three days before the delivery. Its one commit claims to
        // have been written a second after the delivery.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-work")
            .Commit(Sha(1), authored: DefiningDelivery.AddSeconds(1));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The time is the issue's first commit time, as it is: it is not moved to the delivery and it gives
        // no offset, neither a positive one nor one of zero.
        await Assert.That((await pipeline.QueryAsync<(string?, string?, long, long, string?, double?)>(TheIssue)).ToArray())
            .IsEquivalentTo(new (string?, string?, long, long, string?, double?)[] { ("2026-01-09T21:00:01.000Z", null, 0, 1, null, null) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 1, 0, 1, 0, null, null, "complete"),
            ("brief start", 1, 1, 1, 1, 0, 1, 0, 0, null, "complete"),
        });

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 1 | 1 | 0 | 1 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 0 | 1 | 0 |");
        await Assert.That(HoursGivenIn(section)).IsEmpty();
        await Assert.That(section).Contains(
            "- A first commit time after the issue was delivered is kept as it is too, and is counted in its own column. It is compared with nothing: such an issue is in no offset, and its time is not moved to the delivery. A first commit time at the very moment of the delivery is not after it.\n");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, OwnerQuery)).IsEqualTo(OwnerQueryHead + "| delivered | 1 | 0 | NULL |\n| brief start | 1 | 0 | 0 |\n");
    }

    [Test]
    public async Task An_issue_whose_first_commit_is_after_its_delivery_is_in_no_pair_and_on_no_side_of_the_entry_beside_an_issue_that_is()
    {
        // Two issues whose cycle starts with a brief visit on Thursday at noon, both delivered on Friday at
        // 15:00. FAKE-1's one commit claims to be written a second after the delivery. FAKE-2's was written
        // on Wednesday at noon, 24 hours before its first entry into a work status.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddFirstAttempt(github).Commit(Sha(1), authored: DefiningDelivery.AddSeconds(1));
        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 8, 12), delivered: DefiningDelivery);
        AddPullRequestWithOneCommit(github, 7303, "FAKE-2", opened: Local(2026, 1, 7, 13), authored: Local(2026, 1, 7, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both have a first commit time and a first entry into a work status. One has an offset: the pair
        // count, the median and the three counts by the side of the entry are of FAKE-2 alone, and the
        // three add up to the pairs.
        await Assert.That((await pipeline.QueryAsync<(long, long?, long?, long?, double?, long?, long?, long?)>(
            """
            SELECT issue_count, first_commit_issue_count, commit_after_delivery_issue_count, pair_count, median_offset_hours,
                   commit_before_entry_count, commit_at_entry_count, commit_after_entry_count
            FROM first_commit_evidence_per_sprint
            WHERE sprint_id = '41' AND population = 'brief start'
            """)).ToArray()).IsEquivalentTo(new (long, long?, long?, long?, double?, long?, long?, long?)[] { (2, 2, 1, 1, -24d, 1, 0, 0) });

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 2 | 2 | 2 | 2 | 0 | 1 | 0 |\n"
            + "| Cycle starts with a brief visit | 2 | 2 | 2 | 2 | 0 | 1 | 0 |");
        await Assert.That(section).Contains(
            "- Offset for the issues whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours. "
            + "First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0. ");
    }

    [Test]
    public async Task A_first_commit_time_at_the_very_moment_of_the_delivery_is_not_after_it_and_is_paired()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-work")
            .Commit(Sha(1), authored: DefiningDelivery);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The delivery is 27 hours after the first entry into a work status, and so is the commit.
        await Assert.That((await pipeline.QueryAsync<(string?, string?, long, long, string?, double?)>(TheIssue)).ToArray())
            .IsEquivalentTo(new (string?, string?, long, long, string?, double?)[] { ("2026-01-09T21:00:00.000Z", null, 0, 0, null, 27d) });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 1, 0, 0, 0, null, null, "complete"),
            ("brief start", 1, 1, 1, 1, 0, 0, 0, 1, 27d, "complete"),
        });

        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(TableOf(section)).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 1 | 1 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 0 | 0 | 0 |");
        await Assert.That(HoursGivenIn(section)).IsEquivalentTo(new[] { "27.0 hours" });
    }

    [Test]
    public async Task While_the_host_could_not_be_read_whether_a_first_commit_is_after_the_delivery_or_work_was_observed_is_not_known_and_never_zero()
    {
        // Owner decision D125. GitHub refuses its list of pull requests, so the store holds none.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        AddFirstAttempt(github).Commit(Sha(1), authored: DefiningDelivery.AddSeconds(1));
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.Forbidden));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, null, null, null, null, null, null, null, null, "partial"),
            ("brief start", 1, null, null, null, null, null, null, null, null, "partial"),
        });
        await Assert.That(TableOf(SectionOf(await pipeline.ReadReportAsync(41)))).IsEqualTo(
            TableHead
            + "| All issues | 1 | not known | not known | not known | not known | not known | not known |\n"
            + "| Cycle starts with a brief visit | 1 | not known | not known | not known | not known | not known | not known |");
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, OwnerQuery)).IsEqualTo(OwnerQueryHead + "| delivered | NULL | NULL | NULL |\n| brief start | NULL | NULL | NULL |\n");
    }

    [Test]
    public async Task A_row_with_no_issue_in_it_counts_no_first_commit_after_the_delivery_and_no_work_observed_also_while_the_host_could_not_be_read()
    {
        // Owner decision D131. The issue's own type is left out, so no issue is in either row, and GitHub
        // refuses its list of pull requests. A count over no issues rests on no source: it is 0, not "not known".
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        TurnOn(pipeline, FakeJira.IssueTypeStoryId);
        AddFirstAttempt(github).Commit(Sha(1), authored: DefiningDelivery.AddSeconds(1));
        pipeline.Jira.Handler.Override(HttpMethod.Get, $"/api/v3/repos/{FakeGitHub.Repository}/pulls", _ => true, StubHttpHandler.Json("""{"message":"Synthetic refusal"}""", HttpStatusCode.Forbidden));

        await Assert.That(await pipeline.RunAsync("run", "--sprint", "41")).IsEqualTo(1);

        await Assert.That((await pipeline.QueryAsync<(string, string, long, long?, long?)>(
            "SELECT population, coverage, issue_count, commit_after_delivery_issue_count, work_observed_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' ORDER BY population_position")).ToArray())
            .IsEquivalentTo(new (string, string, long, long?, long?)[] { ("delivered", "partial", 0, 0, 0), ("brief start", "partial", 0, 0, 0) });

        // With every other count of the row (ticket 07 built the rule for those), the row reads 0 throughout.
        await Assert.That(TableOf(SectionOf(await pipeline.ReadReportAsync(41)))).IsEqualTo(
            TableHead
            + "| All issues but the types left out | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n"
            + "| Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |");
    }

    [Test]
    public async Task Under_a_read_in_part_a_first_commit_after_the_delivery_that_the_store_holds_is_counted_and_what_it_does_not_hold_is_not_known()
    {
        // Owner decisions D124 and D125. Pull requests are collected from Saturday 10 January, after sprint
        // 41 began. The one pull request got a review on Monday the 12th and is collected; its commit claims
        // to have been written a second after the delivery.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningIssue(pipeline);
        pipeline.Config["github"]!["collectFrom"] = "2026-01-10";
        AddFirstAttempt(github).Commit(Sha(1), authored: DefiningDelivery.AddSeconds(1)).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 12, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The store holds one such issue: that is a count. It holds no issue whose work was observed by a
        // date, and under a read in part that is not a count of none.
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 1, null, 1, null, null, null, "partial"),
            ("brief start", 1, 1, 1, 1, null, 1, null, null, null, "partial"),
        });
        await Assert.That(TableOf(SectionOf(await pipeline.ReadReportAsync(41)))).IsEqualTo(
            TableHead
            + "| All issues | 1 | 1 | 1 | 1 | not known | 1 | not known |\n"
            + "| Cycle starts with a brief visit | 1 | 1 | 1 | 1 | not known | 1 | not known |");
    }
}
