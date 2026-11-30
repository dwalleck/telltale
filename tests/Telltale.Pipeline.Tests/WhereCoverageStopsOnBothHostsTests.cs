using System.Globalization;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// The whole explanation of where the first-commit evidence stops, on synthetic data of both hosts
/// (first-commit start, ticket 08): from every delivered issue, through the routes that name an issue, the
/// attributed pull requests and those opened by the delivery, to a first commit time and an offset, with
/// every reason an issue falls out on the way. One store holds an issue for each case, pull requests on
/// GitHub and on Azure DevOps, an issue delivered between sprints and one of a type left out. The totals, the
/// reasons and the offsets are read as the owner reads them: in the sprint report and through the
/// <c>query</c> command. Nothing is withheld for the number of people behind it (ADR-0009): most of the
/// figures here are of one issue. Everything is invented.
/// </summary>
public class WhereCoverageStopsOnBothHostsTests
{
    private const string AzureDevOpsTool = "fake-azure-devops.synthetic";

    /// <summary>
    /// Seventeen issues, fourteen pull requests on the two hosts, and what Jira lists. B marks an issue whose
    /// cycle starts with a brief visit. Thirteen are delivered in sprint 41 and counted:
    /// <list type="bullet">
    /// <item>FAKE-1 (B): two pull requests on GitHub from branches with its key. The first attempt was closed
    /// without a merge and holds a commit written on Monday the 5th at noon, before the issue was created and
    /// 72 hours before its first entry into a work status.</item>
    /// <item>FAKE-2 (B): a pull request on Azure DevOps with its key in the title, still open, whose commit was
    /// written at the very moment of the entry.</item>
    /// <item>FAKE-3 (B): a pull request on Azure DevOps that only a link in Jira names, completed after the
    /// delivery, whose commit was written three hours after the entry.</item>
    /// <item>FAKE-4 (B): a pull request on GitHub that its branch, its title and a link in Jira all name, with
    /// a commit written two hours before the entry. Jira lists that commit for the issue as well.</item>
    /// <item>FAKE-5: nothing names it.</item>
    /// <item>FAKE-6: Jira lists a pull request for it in a repository that is not configured.</item>
    /// <item>FAKE-7 (B): Jira lists for it the commit that FAKE-2's pull request on Azure DevOps holds.</item>
    /// <item>FAKE-8 and FAKE-9: one pull request on Azure DevOps has the first one's key in its branch name and
    /// the second one's in its title.</item>
    /// <item>FAKE-10: its pull request on GitHub was opened the day after its delivery.</item>
    /// <item>FAKE-11 (B): a pull request on each host, opened at the same moment, with commits written at
    /// different times.</item>
    /// <item>FAKE-12: Jira lists for it a pull request of the GitHub repository that the store does not
    /// hold; another, with its key in the title, is collected.</item>
    /// <item>FAKE-13 (B): its pull request on GitHub has no commit.</item>
    /// </list>
    /// FAKE-14 (B) and FAKE-15 are delivered between the sprints: the first has a pull request with a commit
    /// written 24 hours before its entry, the second nothing. FAKE-16 is of the Spike type, which is left
    /// out, and has a pull request. FAKE-17 is delivered in sprint 42 and has a pull request on Azure DevOps.
    /// </summary>
    private static (FakeGitHub GitHub, FakeAdo Ado) AddEveryCaseOnBothHosts(PipelineHarness pipeline)
    {
        AddDefiningIssueWithoutAHost(pipeline);
        pipeline.Jira.AddSprint42();
        TurnOn(pipeline, FakeIssueType.Spike.Id);
        var (github, ado) = (FakeGitHub.For(pipeline), FakeAdo.For(pipeline));

        FakeIssue Ordinary(string key) => pipeline.Jira.AddIssue(key, Local(2026, 1, 6, 9)).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 7, 9), Workflow.Development)
            .Moved(Local(2026, 1, 9, 9), Workflow.Done);

        github.AddPullRequest(7301, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-first-attempt").Commit(Sha(1), authored: Local(2026, 1, 5, 12)).Closed(Local(2026, 1, 7, 16));
        github.AddPullRequest(7302, Accounts.AuthorTwo, Local(2026, 1, 7, 11)).OnBranch("feature/FAKE-1-second-attempt").Commit(Sha(2), authored: Local(2026, 1, 7, 10)).Merged(Local(2026, 1, 8, 17));

        AddIssueWithABriefStart(pipeline, "FAKE-2", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));
        ado.AddPullRequest(9102, AdoIdentities.AuthorOne, Local(2026, 1, 7, 13)).Titled("FAKE-2: a change").Commit(Sha(3), authored: Local(2026, 1, 7, 12));

        AddIssueWithABriefStart(pipeline, "FAKE-3", firstWorkEntry: Local(2026, 1, 8, 9), delivered: Local(2026, 1, 9, 16));
        ado.AddPullRequest(9103, AdoIdentities.AuthorTwo, Local(2026, 1, 8, 12, 30)).Commit(Sha(4), authored: Local(2026, 1, 8, 12)).Completed(Local(2026, 1, 12, 9));
        pipeline.Jira.LinkPullRequest("FAKE-3", FakeAdo.PullRequestWebUrl(9103), AzureDevOpsTool);

        AddIssueWithABriefStart(pipeline, "FAKE-4", firstWorkEntry: Local(2026, 1, 8, 12), delivered: Local(2026, 1, 9, 15));
        github.AddPullRequest(7304, Accounts.AuthorOne, Local(2026, 1, 8, 11)).OnBranch("feature/FAKE-4-work").Titled("FAKE-4: a change").Commit(Sha(5), authored: Local(2026, 1, 8, 10));
        pipeline.Jira.LinkPullRequest("FAKE-4", FakeGitHub.PullRequestWebUrl(7304));
        pipeline.Jira.LinkCommit("FAKE-4", Sha(5));

        Ordinary("FAKE-5");

        Ordinary("FAKE-6");
        pipeline.Jira.LinkPullRequest("FAKE-6", "https://github.example.invalid/fake-org/fake-unapproved/pull/7398");

        AddIssueWithABriefStart(pipeline, "FAKE-7", firstWorkEntry: Local(2026, 1, 8, 12), delivered: Local(2026, 1, 9, 15));
        pipeline.Jira.LinkCommit("FAKE-7", Sha(3));

        Ordinary("FAKE-8");
        Ordinary("FAKE-9");
        ado.AddPullRequest(9108, AdoIdentities.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-8-work").Titled("FAKE-9: one change for two issues").Commit(Sha(6), authored: Local(2026, 1, 7, 9));

        Ordinary("FAKE-10");
        github.AddPullRequest(7310, Accounts.AuthorTwo, Local(2026, 1, 10, 9)).OnBranch("feature/FAKE-10-work").Commit(Sha(7), authored: Local(2026, 1, 8, 9));

        AddIssueWithABriefStart(pipeline, "FAKE-11", firstWorkEntry: Local(2026, 1, 8, 12), delivered: Local(2026, 1, 9, 15));
        github.AddPullRequest(7311, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-11-on-github").Commit(Sha(8), authored: Local(2026, 1, 7, 8));
        ado.AddPullRequest(9111, AdoIdentities.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-11-on-azure-devops").Commit(Sha(9), authored: Local(2026, 1, 7, 9));

        Ordinary("FAKE-12");
        github.AddPullRequest(7312, Accounts.AuthorTwo, Local(2026, 1, 7, 10)).Titled("FAKE-12: the second attempt").Commit(Sha(10), authored: Local(2026, 1, 7, 9));
        pipeline.Jira.LinkPullRequest("FAKE-12", FakeGitHub.PullRequestWebUrl(7399));

        AddIssueWithABriefStart(pipeline, "FAKE-13", firstWorkEntry: Local(2026, 1, 8, 12), delivered: Local(2026, 1, 9, 15));
        github.AddPullRequest(7313, Accounts.AuthorOne, Local(2026, 1, 7, 10)).OnBranch("feature/FAKE-13-work");

        AddIssueDeliveredBetweenSprints(pipeline, "FAKE-14");
        github.AddPullRequest(7314, Accounts.AuthorOne, Local(2026, 1, 16, 10)).OnBranch("feature/FAKE-14-work").Commit(Sha(11), authored: Local(2026, 1, 15, 12));
        pipeline.Jira.AddIssue("FAKE-15", Local(2026, 1, 6, 9)).AssignedTo(People.Two).InSprints(41)
            .Moved(Local(2026, 1, 15, 9), Workflow.Development)
            .Moved(Local(2026, 1, 19, 10, 20), Workflow.Done);

        AddIssueOfAnExcludedType(pipeline, "FAKE-16", firstWorkEntry: Local(2026, 1, 7, 12), delivered: Local(2026, 1, 9, 14));
        github.AddPullRequest(7316, Accounts.AuthorTwo, Local(2026, 1, 7, 9)).OnBranch("feature/FAKE-16-work").Commit(Sha(12), authored: Local(2026, 1, 6, 12));

        pipeline.Jira.AddIssue("FAKE-17", Local(2026, 1, 19, 11)).AssignedTo(People.One).InSprints(42)
            .Moved(Local(2026, 1, 20, 9), Workflow.Development)
            .Moved(Local(2026, 1, 22, 9), Workflow.Done);
        ado.AddPullRequest(9117, AdoIdentities.AuthorTwo, Local(2026, 1, 20, 12)).Titled("FAKE-17: a change").Commit(Sha(13), authored: Local(2026, 1, 20, 10));
        return (github, ado);
    }

    /// <summary>The whole section of sprint 41's report over <see cref="AddEveryCaseOnBothHosts"/>.</summary>
    private const string TheTablesOfSprint41 =
        """
        ## First commit evidence

        | Delivered in this sprint | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 13 | 8 | 7 | 4 | 1 | 0 | 1 |
        | Cycle starts with a brief visit | 7 | 6 | 6 | 4 | 1 | 0 | 0 |

        | Delivered between sprints, in the whole store | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 2 | 1 | 1 | 1 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 0 | 0 | 0 |

        """;

    private const string TheOffsets =
        "- Offset for the issues whose cycle starts with a brief visit: 4 have one, and the median offset is -1.0 hours. First commit time before the first entry into a work status: 2; at the same moment: 1; after it: 1. " + OffsetExplained
        + "- Offset for the issues delivered between sprints whose cycle starts with a brief visit: 1 has one, and the median offset is -24.0 hours. First commit time before the first entry into a work status: 1; at the same moment: 0; after it: 0.\n"
        + "- An issue's pull requests are";

    private const string TheCommitsJiraLists =
        """

        ### Commits Jira lists for an issue

        | Commits Jira lists for the issues delivered in this sprint | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |
        | --- | ---: | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 2 | 0 | 0 | 0 | 1 |
        | Cycle starts with a brief visit | 2 | 0 | 0 | 0 | 1 |

        | Commits Jira lists for the issues delivered between sprints, in the whole store | Found in one pull request | Found in several pull requests | In none | Search not complete | In a pull request of the issue |
        | --- | ---: | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 |

        """;

    private const string TheReasons =
        """

        ### Why an issue has no first commit time

        | Delivered in this sprint | Without a first commit time | No match | No match, search not complete | Outside scope | Candidate only | Conflicting attribution | Opened after the delivery only | First pull request ambiguous | History missing | No usable date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 9 | 1 | 0 | 1 | 1 | 2 | 1 | 1 | 1 | 1 |
        | Cycle starts with a brief visit | 3 | 0 | 0 | 0 | 1 | 0 | 0 | 1 | 0 | 1 |

        | Delivered between sprints, in the whole store | Without a first commit time | No match | No match, search not complete | Outside scope | Candidate only | Conflicting attribution | Opened after the delivery only | First pull request ambiguous | History missing | No usable date |
        | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 1 | 1 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |
        | Cycle starts with a brief visit | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 | 0 |

        """;

    private const string TheRoutes =
        """

        ### By which route a pull request names an issue

        | Delivered in this sprint | Key in the source branch | Key in the title | Link in Jira | By any route |
        | --- | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 6 | 4 | 3 | 10 |
        | Cycle starts with a brief visit | 4 | 2 | 2 | 6 |

        | Delivered between sprints, in the whole store | Key in the source branch | Key in the title | Link in Jira | By any route |
        | --- | ---: | ---: | ---: | ---: |
        | All issues but the types left out | 1 | 0 | 0 | 1 |
        | Cycle starts with a brief visit | 1 | 0 | 0 | 1 |

        """;

    private const string WhatWasRead =
        """

        ### What was read

        | Source | This sprint's rows | Rows of the issues delivered between sprints |
        | --- | --- | --- |
        | GitHub | read | read |
        | Azure DevOps | read | read |
        | Pull requests Jira lists | held for every issue | held for every issue |
        | Commits Jira lists | held for every issue | held for every issue |

        """;

    [Test]
    public async Task The_report_takes_every_delivered_issue_from_the_routes_that_name_it_to_its_offset_and_gives_each_one_without_a_first_commit_time_its_reason()
    {
        await using var pipeline = new PipelineHarness();
        AddEveryCaseOnBothHosts(pipeline);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // Thirteen issues in the sprint. Ten are named by a route, eight have an attributed pull request,
        // seven have one opened by the delivery, and four have a first commit time. The nine without one
        // are each under one reason. An attempt that was closed without a merge, one that is still open
        // and one completed after the delivery give a time like any other: nothing here asks for a merge.
        var section = SectionOf(await pipeline.ReadReportAsync(41));
        await Assert.That(section).StartsWith(TheTablesOfSprint41.ReplaceLineEndings("\n"));
        await Assert.That(section).Contains(TheOffsets);
        await Assert.That(section).Contains(TheCommitsJiraLists.ReplaceLineEndings("\n"));
        await Assert.That(section).Contains(TheReasons.ReplaceLineEndings("\n"));
        await Assert.That(section).Contains(TheRoutes.ReplaceLineEndings("\n"));
        await Assert.That(section).Contains(WhatWasRead.ReplaceLineEndings("\n"));

        // Everything was read, on both hosts: no number is short or unknown, and no line says one may be.
        await Assert.That(section).DoesNotContain("not known", StringComparison.OrdinalIgnoreCase).And.DoesNotContain("were not all read").And.DoesNotContain("may be short").And.DoesNotContain("more pull requests may hold");
    }

    [Test]
    public async Task The_owners_query_gives_the_same_totals_reasons_routes_and_offsets_and_what_each_source_was()
    {
        await using var pipeline = new PipelineHarness();
        AddEveryCaseOnBothHosts(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // From all issues to an offset, for every sprint and for the issues delivered between sprints.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline,
            "SELECT sprint_id, population, coverage, issue_count, any_route_issue_count, attributed_issue_count, opened_by_delivery_issue_count, first_commit_issue_count, pair_count, median_offset_hours, commit_before_entry_count, commit_at_entry_count, commit_after_entry_count "
            + "FROM first_commit_evidence_per_sprint ORDER BY sprint_id IS NULL, sprint_id, population_position;")).IsEqualTo(
            """
            | sprint_id | population | coverage | issue_count | any_route_issue_count | attributed_issue_count | opened_by_delivery_issue_count | first_commit_issue_count | pair_count | median_offset_hours | commit_before_entry_count | commit_at_entry_count | commit_after_entry_count |
            | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
            | 41 | delivered | complete | 13 | 10 | 8 | 7 | 4 | NULL | NULL | NULL | NULL | NULL |
            | 41 | brief start | complete | 7 | 6 | 6 | 6 | 4 | 4 | -1 | 2 | 1 | 1 |
            | 42 | delivered | complete | 1 | 1 | 1 | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | 42 | brief start | complete | 0 | 0 | 0 | 0 | 0 | 0 | NULL | 0 | 0 | 0 |
            | NULL | delivered | complete | 2 | 1 | 1 | 1 | 1 | NULL | NULL | NULL | NULL | NULL |
            | NULL | brief start | complete | 1 | 1 | 1 | 1 | 1 | 1 | -24 | 1 | 0 | 0 |

            """.ReplaceLineEndings("\n"));

        // The routes overlap: six, four and three issues are ten issues, not thirteen.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline,
            "SELECT key_in_branch_issue_count, key_in_title_issue_count, jira_link_issue_count, any_route_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered';")).IsEqualTo(
            "| key_in_branch_issue_count | key_in_title_issue_count | jira_link_issue_count | any_route_issue_count |\n| --- | --- | --- | --- |\n| 6 | 4 | 3 | 10 |\n");

        // The issues without a first commit time and the reasons, which add up to them in every row.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline,
            "SELECT sprint_id, population, issue_count - first_commit_issue_count AS without_a_first_commit_time, no_first_commit_issue_count, "
            + "no_match_issue_count + no_match_search_incomplete_issue_count + outside_scope_issue_count + candidate_only_issue_count + conflicting_attribution_issue_count "
            + "+ post_delivery_only_issue_count + ambiguous_first_pr_issue_count + missing_history_issue_count + unusable_date_issue_count AS every_reason "
            + "FROM first_commit_evidence_per_sprint ORDER BY sprint_id IS NULL, sprint_id, population_position;")).IsEqualTo(
            """
            | sprint_id | population | without_a_first_commit_time | no_first_commit_issue_count | every_reason |
            | --- | --- | --- | --- | --- |
            | 41 | delivered | 9 | 9 | 9 |
            | 41 | brief start | 3 | 3 | 3 |
            | 42 | delivered | 0 | 0 | 0 |
            | 42 | brief start | 0 | 0 | 0 |
            | NULL | delivered | 1 | 1 | 1 |
            | NULL | brief start | 0 | 0 | 0 |

            """.ReplaceLineEndings("\n"));
        await Assert.That(await HarnessSteps.QueryAsync(pipeline,
            "SELECT no_match_issue_count, no_match_search_incomplete_issue_count, outside_scope_issue_count, candidate_only_issue_count, conflicting_attribution_issue_count, post_delivery_only_issue_count, "
            + "ambiguous_first_pr_issue_count, missing_history_issue_count, unusable_date_issue_count FROM first_commit_evidence_per_sprint WHERE sprint_id = '41' AND population = 'delivered';")).IsEqualTo(
            "| no_match_issue_count | no_match_search_incomplete_issue_count | outside_scope_issue_count | candidate_only_issue_count | conflicting_attribution_issue_count | post_delivery_only_issue_count | "
            + "ambiguous_first_pr_issue_count | missing_history_issue_count | unusable_date_issue_count |\n"
            + "| --- | --- | --- | --- | --- | --- | --- | --- | --- |\n"
            + "| 1 | 0 | 1 | 1 | 2 | 1 | 1 | 1 | 1 |\n");

        // What each source was, for every sprint.
        await Assert.That(await HarnessSteps.QueryAsync(pipeline, "SELECT source, GROUP_CONCAT(DISTINCT state) AS states, COUNT(*) AS sprint_rows FROM first_commit_source_per_sprint GROUP BY source ORDER BY MIN(source_position);")).IsEqualTo(
            """
            | source | states | sprint_rows |
            | --- | --- | --- |
            | github | read | 3 |
            | ado | read | 3 |
            | jira development links | read | 3 |
            | jira commit links | read | 3 |

            """.ReplaceLineEndings("\n"));
    }

    [Test]
    public async Task Neither_the_report_nor_what_query_prints_holds_an_issue_key_a_pull_request_number_a_commit_or_a_time_of_any_one_issue()
    {
        await using var pipeline = new PipelineHarness();
        var (github, ado) = AddEveryCaseOnBothHosts(pipeline);
        await pipeline.RunAllAsync(["run", "--sprint", "41"]);
        var report = await pipeline.ReadReportAsync(41);
        var queried = await HarnessSteps.QueryEveryMetricViewAsync(pipeline);

        // What is scanned holds the figures: the report's tables of reasons and routes, and both views in
        // what query printed.
        await Assert.That(report).Contains("### Why an issue has no first commit time").And.Contains("### By which route a pull request names an issue").And.Contains("### What was read");
        await Assert.That(queried).Contains("| conflicting_attribution_issue_count |").And.Contains("| any_route_issue_count |").And.Contains("| jira development links |");
        await Assert.That((github.PullRequests.Count, ado.PullRequests.Count)).IsEqualTo((9, 5));

        // The store does hold what is looked for: the keys, the commits, and the moments in the form it
        // writes a time in. So their absence from the report and from what query prints is not for want
        // of anything to show.
        var store = (await pipeline.ReadAllFilesAsync())["store.db"];
        await Assert.That(store).Contains("FAKE-12").And.Contains(Sha(13)).And.Contains("2026-01-07T16:00:00.000Z").And.Contains("2026-01-05T18:00");

        // No issue's key, no pull request's number, no commit and no moment of any one issue. Every such
        // moment in sprint 41 but one is on a day strictly inside it (the 6th to the 18th of January), and
        // no such day is written anywhere, in any form of a time; nor are the days of the issue of sprint
        // 42. The others are the first commit of the first issue, on the day the sprint began, and the two
        // deliveries between the sprints, on the day it ended: those are looked for as the store writes a
        // time and as the team's zone reads it.
        string[] notShown =
        [
            "FAKE-",
            .. github.PullRequests.Select(pullRequest => pullRequest.Number.ToString(CultureInfo.InvariantCulture)),
            .. ado.PullRequests.Select(pullRequest => pullRequest.Number.ToString(CultureInfo.InvariantCulture)),
            "7398", "7399",
            .. github.Shas, .. ado.Shas,
            .. Enumerable.Range(6, 13).Select(day => $"2026-01-{day.ToString("00", CultureInfo.InvariantCulture)}"),
            "2026-01-20", "2026-01-22",
            "2026-01-05T18:00", "2026-01-05 12:00", "2026-01-19T16:15", "2026-01-19 10:15", "2026-01-19T16:20", "2026-01-19 10:20",
        ];
        var shown = new[] { (Where: "the report", Text: report), (Where: "query", Text: queried) };
        await Assert.That((from place in shown from text in notShown where place.Text.Contains(text, StringComparison.OrdinalIgnoreCase) select $"'{text}' in {place.Where}").ToList()).IsEmpty();
    }
}
