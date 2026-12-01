using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The first-commit evidence for the spec's defining case (first-commit start, ticket 02; GLOSSARY: First
/// attributed PR commit): an issue whose first visit to a work status was brief has two pull requests whose
/// branches hold its key, and the one opened first, which was abandoned, gives the first commit time. The
/// fixture is <see cref="AddDefiningCase"/>; the synthetic host is <see cref="FakeGitHub"/>.
/// </summary>
public class FirstCommitEvidenceTests
{
    /// <summary>Every row of the view for sprint 41, the populations in the report's order.</summary>
    private const string Coverage =
        """
        SELECT population, issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count,
               commit_predates_creation_issue_count, pair_count, median_offset_hours, coverage
        FROM first_commit_evidence_per_sprint
        WHERE sprint_id = '41'
        ORDER BY population_position
        """;

    /// <summary>The view's rows for the defining case: one issue, covered, in both populations. The pair and its offset are given for the brief-start subset alone (owner decision D125).</summary>
    private static readonly (string, long, long?, long?, long?, long?, long?, double?, string)[] CoverageOfTheDefiningCase =
    [
        ("delivered", 1, 1, 1, 1, 1, null, null, "complete"),
        ("brief start", 1, 1, 1, 1, 1, 1, -72d, "complete"),
    ];

    /// <summary>The section of the defining case, whole.</summary>
    private const string SectionOfTheDefiningCase =
        """
        ## First commit evidence

        | Delivered in this sprint | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues | 1 | 1 | 1 | 1 | 1 | 0 | 0 |
        | Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 | 0 | 0 |

        | Delivered between sprints, in the whole store | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

        - The second table is of the issues delivered between sprint windows, in the whole store: they are in no sprint's rows, and the table is the same in every sprint's report.
        - Offset for the issues whose cycle starts with a brief visit: 1 has one, and the median offset is -72.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0. The offset is the first commit time minus the first entry into a work status, in elapsed hours: a negative offset means the commit is the earlier of the two. An issue has an offset only when both times are there to compare: a missing one is never filled in from the other.
        - Offset for the issues delivered between sprints whose cycle starts with a brief visit: none has one, so there is no median.
        - An issue's pull requests are those of the configured repositories for which the issue's key and no other key is found: in the source branch name, in the title, or through a link to the pull request among an issue's development links in Jira, which stands for that issue's key. Of those opened by the moment the issue was delivered, the one opened first gives the first commit time: the earliest author time in its commit history, whether it was merged or closed without a merge since, or is still open. A pull request opened later never replaces it, and several opened at the same earliest moment give the time only when the history of every one of them gives an earliest author time and it is the same moment: otherwise the issue has no first commit time, since none of them is chosen over another.
        - Jira's development links are as of each issue's last change in Jira: they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. A pull request linked to an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: one linked after the issue's sprint has closed can wait for it.
        - A first commit time before the issue was created is kept as it is, and is counted in its own column: it is not moved to the creation time.
        - A first commit time after the issue was delivered is kept as it is too, and is counted in its own column. It is compared with nothing: such an issue is in no offset, and its time is not moved to the delivery. A first commit time at the very moment of the delivery is not after it.
        - Work observed by a known date: the issue has no first commit time for want of a history or of a usable date (the columns "History missing" and "No usable date" of the fifth and the sixth table), and the commit history of another pull request of the issue, opened by the delivery, gives an earliest author time that is not after the delivery: another than its first pull request or, where Jira lists for it alone a pull request that the store does not hold, any that the store holds. That time says work existed by then. It is not the first commit time, and such an issue is in no offset.
        - This stands beside the Jira figures above and changes none of them. The first entry into a work status is the one Jira recorded, also for an issue whose cycle time is left out because its cycle starts with a brief visit.
        - A commit time says that work existed by that moment, not how much effort it took. No figure here is reported per person.

        ### Commits Jira lists for an issue

        | Commits Jira lists for the issues delivered in this sprint | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |
        | --- | ---: | ---: | ---: | ---: | ---: |
        | All issues | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 |

        | Commits Jira lists for the issues delivered between sprints, in the whole store | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |
        | --- | ---: | ---: | ---: | ---: | ---: |
        | All issues | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 |

        - The third and the fourth table are of the commits Jira lists among an issue's development links. Each is looked for by its SHA in the commit history of every collected pull request of the configured repositories, whatever the pull request's branch name and title, and whether it was merged, closed without a merge or is still open. An issue is counted once: under one pull request when one of those histories holds such a commit, under several when more than one does, and under none when none does and everything that could hold one was read whole. The search is not complete when no pull request was found and a commit history was not read whole, or a host was not read in full, or a host's pull requests are collected from a start date (collectFrom), whenever the issue was delivered: a pull request of any age can hold the commit; or when the commits Jira lists for the issue are not held as the issue is now. That is not a search that found none. An issue whose commits Jira lists are held, as the issue is now, and for which Jira lists none is in none of the four.
        - A pull request that holds such a commit is a candidate for the issue and no more: a commit two things share does not say that the pull request is the issue's. Holding the commit does not put it among the issue's pull requests in the first two tables, gives the issue no first commit time and no offset, and never makes it the issue's first pull request; and it takes no pull request from an issue that has one by its key or by a link. The last column counts the issues of which a pull request that is the issue's own, by a key or a link, holds such a commit: there the commit agrees with the key or the link, and the pull request is still counted once.
        - The commits Jira lists are as of each issue's last change in Jira, as its links to pull requests are: they are read again for an issue when its update time has moved, for every issue at a backfill, and at every sync for each issue of the sprint that is active then. A commit that names an issue without moving that time is seen at a later sync while the issue is in the active sprint, and otherwise at the next backfill at the latest: one made after the issue's sprint has closed can wait for it.

        ### Why an issue has no first commit time

        | Delivered in this sprint | Without a first commit time | No match | No match, search not complete | Outside scope | Candidate only | Conflicting attribution | Opened after the delivery only | First pull request ambiguous | History missing | No usable date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

        | Delivered between sprints, in the whole store | Without a first commit time | No match | No match, search not complete | Outside scope | Candidate only | Conflicting attribution | Opened after the delivery only | First pull request ambiguous | History missing | No usable date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

        - The fifth and the sixth table say why an issue has no first commit time. "Without a first commit time" is the number of such issues, and each of them is counted once, in one of the columns after it.
        - No match: no pull request of the configured repositories names the issue by its key or through a link in Jira, Jira lists none for it outside those repositories, and no commit Jira lists for it is in a commit history the store holds; and for this issue nothing that could say otherwise was left unread: the hosts and the pull requests Jira lists were read for its row (the table under "What was read"), the commits Jira lists for the issue itself are held, and where it lists one, every history that could hold it was read whole (the third and the fourth table). Such an issue may be one that needed no code: nothing here says that a delivered issue had a pull request.
        - No match, search not complete: nothing was found for the issue either, and that is not a finding that there is nothing: a source of its row was not read in full, or the commits Jira lists for it are not held as the issue is now, or one of them was looked for and the search was not complete.
        - Outside scope: Jira lists for the issue a pull request outside the configured repositories, which the tool does not read, and nothing else was found for it.
        - Candidate only: a commit Jira lists for the issue is in the commit history of a pull request, and no pull request of the configured repositories was found that names the issue by its key or through a link. A shared commit attributes nothing.
        - Conflicting attribution: every pull request of the configured repositories that names the issue has another issue's key found for it as well, so none is attributed to it.
        - Opened after the delivery only: every pull request attributed to the issue was opened after the issue was delivered. Such a pull request is kept and never gives the first commit time.
        - First pull request ambiguous: of the pull requests attributed to the issue, several were opened at the same moment, the earliest of those opened by its delivery, and their commit histories do not all give the same earliest author time.
        - History missing: the commit history of the issue's first pull request was not read, could not be read or cannot be shown to be whole. An issue for which Jira lists a pull request of a configured repository that the store does not hold, and lists it for no other issue, is counted here too, whatever else holds of it: that pull request may be its first. One Jira lists for two issues or more is attributed to none of them, as a pull request with two keys found for it is.
        - No usable date: the commit history of the issue's first pull request was read whole and gives no earliest author time: it lists no commit, or a commit in it has no author time.

        ### By which route a pull request names an issue

        | Delivered in this sprint | Key in the source branch | Key in the title | Link in Jira | By any route |
        | --- | ---: | ---: | ---: | ---: |
        | All issues | 1 | 0 | 0 | 1 |
        | Cycle starts with a brief visit | 1 | 0 | 0 | 1 |

        | Delivered between sprints, in the whole store | Key in the source branch | Key in the title | Link in Jira | By any route |
        | --- | ---: | ---: | ---: | ---: |
        | All issues | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 |

        - The seventh and the eighth table count the issues that a pull request of the configured repositories names, by the route that names them: the issue's key is in the pull request's source branch name, or in its title, or Jira lists the pull request among the issue's development links. The routes overlap: an issue named by two of them is in both columns, and once under "By any route", so the three need not add up to it.
        - An issue named by a route has an attributed pull request in the first two tables unless every pull request that names it has another issue's key found for it as well, or is one Jira lists that the store does not hold: such an issue is under "Conflicting attribution" or "History missing" in the fifth and the sixth table. The other way round, an issue under either of those need not be named by a route: a key that two stored issues have names neither of them, by any route, and a pull request or a link with that key can still put either of them under one of the two.

        ### What was read

        | Source | This sprint's rows | Rows of the issues delivered between sprints |
        | --- | --- | --- |
        | GitHub | read | read |
        | Pull requests Jira lists | held for every issue | held for every issue |
        | Commits Jira lists | held for every issue | held for every issue |

        - The table says what each source of this section's numbers was when they were built. The first two tables, and the seventh and the eighth, rest on the pull request hosts and on the pull requests Jira lists among an issue's development links. The third and the fourth rest on the commits Jira lists there as well, and so do the fifth and the sixth.
        - "Read" is said of a host whose last read ended, went through every repository configured for it and ran with this evidence turned on, when no start date counts against the column's rows. "Held for every issue" is said of the pull requests Jira lists, and of the commits it lists, when the store holds them for every issue in the column's rows as the issue is now, whatever became of the last read of them.

        """;

    [Test]
    public async Task The_abandoned_first_attempt_gives_the_first_commit_time_and_the_report_sets_it_72_hours_before_the_first_work_status_entry()
    {
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(CoverageOfTheDefiningCase);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).IsEqualTo(SectionOfTheDefiningCase.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task The_evidence_of_both_pull_requests_is_kept_and_the_earliest_time_is_an_author_time_from_the_last_page_of_the_history()
    {
        // Two rows a page: the first attempt's three commits are two pages, and the Monday commit is on the second.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        github.PageSize = 2;

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Every commit of both pull requests, each with its author time and never its committer time: the
        // Sunday on which one commit was committed is nowhere.
        await Assert.That((await pipeline.QueryAsync<(long, string, string)>("SELECT pr_number, sha, authored FROM pull_request_commit ORDER BY pr_number, authored")).ToArray()).IsEquivalentTo(new[]
        {
            (7301L, Sha(3), "2026-01-05T18:00:00.000Z"),
            (7301L, Sha(1), "2026-01-06T15:30:00.000Z"),
            (7301L, Sha(2), "2026-01-06T15:45:00.000Z"),
            (7302L, Sha(4), "2026-01-07T16:00:00.000Z"),
        });
        await Assert.That(github.Requests.Where(request => request.Path == FakeGitHub.CommitsPath(FirstAttempt)).Select(request => request.Query.GetValueOrDefault("page", "1"))).IsEquivalentTo(new[] { "1", "2" });

        // Both are the issue's, each with the earliest author time of its own history. The one opened first is
        // the selected one, though it was closed without a merge and the other was merged.
        await Assert.That((await pipeline.QueryAsync<(long, string, string, string, long, long)>(
            "SELECT pr_number, opened, commits, earliest_commit, opened_after_delivery, selected FROM first_commit_pr ORDER BY pr_number")).ToArray()).IsEquivalentTo(new[]
        {
            (7301L, "2026-01-06T16:00:00.000Z", "read", "2026-01-05T18:00:00.000Z", 0L, 1L),
            (7302L, "2026-01-07T17:00:00.000Z", "read", "2026-01-07T16:00:00.000Z", 0L, 0L),
        });

        // The time is before the issue was created (Tuesday 15:00 UTC) and is kept as it is, flagged.
        await Assert.That((await pipeline.QueryAsync<(string, string, long, long, string, string?, long, double)>(
            "SELECT e.issue_id, e.first_work_entry, e.attributed_pr_count, e.opened_by_delivery_pr_count, e.first_commit, e.reason, e.commit_predates_creation, e.offset_days FROM first_commit_issue e")).ToArray()).IsEquivalentTo(new (string, string, long, long, string, string?, long, double)[]
        {
            (pipeline.Jira.IdOf("FAKE-1"), "2026-01-08T18:00:00.000Z", 2L, 2L, "2026-01-05T18:00:00.000Z", null, 1L, -3d),
        });
    }

    [Test]
    public async Task A_later_sync_and_a_rebuild_neither_count_the_issue_twice_nor_move_its_first_commit_to_the_pull_request_that_changed_last()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        github.PageSize = 2;
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The merged pull request changes after the first read: a review moves its last update, so it is read
        // again and written last. The abandoned one is as stored, and nothing of it is asked for again.
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Reviewed(Accounts.Reviewer, "COMMENTED", Local(2026, 1, 20, 12));
        await pipeline.RunAllAsync(["run", "--sprint", "41"], ["backfill"], ["derive"], ["report", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(CoverageOfTheDefiningCase);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).IsEqualTo(SectionOfTheDefiningCase.ReplaceLineEndings("\n"));
        await Assert.That((await pipeline.QueryAsync<long>("SELECT pr_number FROM first_commit_pr WHERE selected = 1")).ToArray()).IsEquivalentTo(new[] { 7301L });

        // One issue, two pull requests and four commits, as after the first read.
        await Assert.That((await pipeline.QueryAsync<(long, long, long, long)>(
            "SELECT (SELECT COUNT(*) FROM issue), (SELECT COUNT(*) FROM pull_request), (SELECT COUNT(*) FROM pull_request_commit), (SELECT COUNT(*) FROM pull_request_issue_key)")).ToArray())
            .IsEquivalentTo(new[] { (1L, 2L, 4L, 2L) });

        // The first read asked for the first attempt's two pages and the merged one's page; the second for the
        // merged one's again, since its entry had changed; the backfill for none, since nothing had.
        await Assert.That(github.CommitsAskedFor).IsEquivalentTo(new[] { FirstAttempt, FirstAttempt, Merged, Merged });
    }

    [Test]
    [Arguments("count")]
    [Arguments("exclude")]
    public async Task Every_Jira_figure_is_what_it_is_without_the_evidence_under_either_treatment_of_brief_visits(string treatment)
    {
        // The same store twice: once with a pull request host and no evidence, once with the evidence turned on.
        await using var withoutEvidence = new PipelineHarness();
        await using var withEvidence = new PipelineHarness();
        foreach (var pipeline in new[] { withoutEvidence, withEvidence })
        {
            AddDefiningCase(pipeline);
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
        await Assert.That(SectionOf(report)).IsEqualTo(SectionOfTheDefiningCase.ReplaceLineEndings("\n"));
        await Assert.That(report.Replace("\n" + SectionOf(report), "", StringComparison.Ordinal)).IsEqualTo(await withoutEvidence.ReadReportAsync(41));

        // Under exclude the issue has no cycle time and no cycle start, and its first entry into a work status is still the one Jira recorded.
        await Assert.That((await withEvidence.QueryAsync<(long, string)>("SELECT c.cycle_start IS NULL, e.first_work_entry FROM issue_cycle c JOIN first_commit_issue e ON e.issue_id = c.issue_id")).ToArray())
            .IsEquivalentTo(new[] { (treatment == "exclude" ? 1L : 0L, "2026-01-08T18:00:00.000Z") });
    }

    [Test]
    public async Task No_issue_key_pull_request_number_commit_or_branch_is_in_the_report_in_what_query_prints_or_on_the_console()
    {
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var ran = pipeline.Out.ToString().Replace(pipeline.Directory, "", StringComparison.Ordinal);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);

        // The scan reads what the evidence is in: the store holds the key and the commits, and the report and the view the section.
        var files = await pipeline.ReadAllFilesAsync();
        var report = files[Path.Combine("reports", "sprint-41.md")];
        await Assert.That(files["store.db"]).Contains("FAKE-1").And.Contains(Sha(3));
        await Assert.That(report).Contains(Heading);
        await Assert.That(queried).Contains("| brief start |");

        // What may be stored and never shown: the issue's key, the pull requests' numbers, the commits.
        string[] notShown = ["FAKE-", "7301", "7302", .. github.Shas];
        var shown = new[] { (Where: "the report", Text: report), (Where: "query", Text: queried), (Where: "standard output", Text: ran), (Where: "standard error", Text: pipeline.Error.ToString()) };
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();

        // What may not be written anywhere, the store included: a branch name or a title, whoever wrote or
        // committed a commit, its message, an account.
        string[] forbidden = [.. github.ForbiddenText, .. pipeline.Jira.ForbiddenText];
        await Assert.That(forbidden).Contains("feature/FAKE-1-first-attempt").And.Contains(FakeCommit.AuthorName).And.Contains(FakeCommit.CommitterEmail).And.Contains(github.PullRequests[0].Commits[0].Message);
        var written = files.Select(file => (Where: file.Key, Text: file.Value)).Concat(shown);
        await Assert.That((from place in written from text in forbidden where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
    }

    [Test]
    public async Task An_issue_with_an_ordinary_start_has_its_evidence_kept_and_is_in_no_pair()
    {
        // Beside the defining case, FAKE-2: in Development from Wednesday 09:00 for two days, so its cycle does
        // not start with a brief visit. Its one pull request has a commit written two hours before that.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        pipeline.Jira.AddIssue("FAKE-2", Local(2026, 1, 6, 9)).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 7, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);
        github.AddPullRequest(7303, Accounts.AuthorTwo, Local(2026, 1, 7, 8)).OnBranch("feature/FAKE-2-work").Commit(Sha(5), authored: Local(2026, 1, 7, 7));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Both issues are covered. The pair and the median are of the brief-start issue alone (owner decision D125).
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 2, 2, 2, 2, 1, null, null, "complete"),
            ("brief start", 1, 1, 1, 1, 1, 1, -72d, "complete"),
        });

        // The ordinary start's evidence is in the store all the same, its offset with it.
        await Assert.That((await pipeline.QueryAsync<(string, double)>("SELECT first_commit, offset_days * 24 FROM first_commit_issue WHERE issue_id = @id", new { id = pipeline.Jira.IdOf("FAKE-2") })).ToArray())
            .IsEquivalentTo(new[] { ("2026-01-07T13:00:00.000Z", -2d) });
    }

    [Test]
    public async Task A_commit_dated_in_the_future_does_not_move_the_as_of_time()
    {
        // Owner decision D127. An author time is what a commit claims, not a time a host vouches for. One
        // commit of the merged pull request, which is not the first, claims to be of next year.
        await using var pipeline = new PipelineHarness();
        var github = AddDefiningCase(pipeline);
        github.PullRequests.Single(pullRequest => pullRequest.Number == Merged).Commit(Sha(6), authored: Local(2027, 1, 1, 12));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The as-of time is the clock's: 3 February 2026, noon in the team's zone.
        await Assert.That((await pipeline.QueryAsync<string>("SELECT authored FROM pull_request_commit WHERE sha = @sha", new { sha = Sha(6) })).ToArray()).IsEquivalentTo(new[] { "2027-01-01T18:00:00.000Z" });
        await Assert.That((await pipeline.QueryAsync<string>("SELECT as_of FROM data_quality")).ToArray()).IsEquivalentTo(new[] { "2026-02-03T18:00:00.000Z" });
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(CoverageOfTheDefiningCase);
    }

    [Test]
    public async Task With_no_work_status_listed_for_brief_visits_there_is_no_brief_start_row_and_no_offset()
    {
        // Without a threshold no cycle is looked at for a brief visit, so there is no such subset: not a subset of none.
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);
        pipeline.Config.Remove("briefVisitThresholds");

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 1, 1, null, null, "complete"),
        });
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).Contains("| All issues | 1 | 1 | 1 | 1 | 1 | 0 | 0 |\n\n" + BetweenSprintsTableHead + "| All issues | 0 | 0 | 0 | 0 | 0 | 0 | 0 |\n\n" + BetweenSprintsExplained + "- An issue's pull requests are");
        await Assert.That(section).DoesNotContain("brief visit:").And.DoesNotContain("Cycle starts with a brief visit |");
    }

    [Test]
    public async Task An_offset_that_rounds_to_zero_is_printed_without_a_sign()
    {
        // Owner decision D129. One issue whose cycle starts with a brief visit, on Thursday at noon; its
        // pull request's one commit was written two minutes before that, which is -0.03 hours.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 6, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 8, 12), Workflow.Development)
            .Moved(Local(2026, 1, 8, 12).AddSeconds(20), Workflow.Review)
            .Moved(Local(2026, 1, 9, 15), Workflow.Done);
        FakeGitHub.For(pipeline).AddPullRequest(FirstAttempt, Accounts.AuthorOne, Local(2026, 1, 8, 13)).OnBranch("feature/FAKE-1-work")
            .Commit(Sha(1), authored: Local(2026, 1, 8, 11, 58));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // The view keeps the offset as it is, negative; the report rounds it to one decimal and prints zero as zero.
        await Assert.That((await pipeline.QueryAsync<double>("SELECT median_offset_hours FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'brief start'")).Single()).IsEqualTo(-2d / 60).Within(1e-9);
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains("1 has one, and the median offset is 0.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0.");
    }

    [Test]
    [Arguments(27, "0.5")]
    [Arguments(-27, "-0.5")]
    [Arguments(9, "0.2")]
    [Arguments(-9, "-0.2")]
    public async Task An_offset_half_way_between_two_tenths_of_an_hour_is_rounded_away_from_zero(int minutes, string shown)
    {
        // One issue whose cycle starts with a brief visit, on Thursday at noon; its pull request's one commit
        // was written that many minutes after it, or before it. 27 minutes is 0.45 hours and 9 minutes 0.15
        // hours, each half way between two tenths, which a binary number holds only nearly: the report rounds
        // the decimal value, half away from zero, so neither rests on which side of it the binary value fell.
        // One that rounds to zero is still 0.0 (owner decision D129), as the test above pins.
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 6, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(Local(2026, 1, 8, 12), Workflow.Development)
            .Moved(Local(2026, 1, 8, 12).AddSeconds(20), Workflow.Review)
            .Moved(Local(2026, 1, 9, 15), Workflow.Done);
        FakeGitHub.For(pipeline).AddPullRequest(FirstAttempt, Accounts.AuthorOne, Local(2026, 1, 8, 13)).OnBranch("feature/FAKE-1-work")
            .Commit(Sha(1), authored: Local(2026, 1, 8, 12).AddMinutes(minutes));

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).Contains($"1 has one, and the median offset is {shown} hours.");
    }
}
