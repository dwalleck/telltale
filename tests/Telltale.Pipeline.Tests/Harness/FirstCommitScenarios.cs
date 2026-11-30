using System.Globalization;
using System.Text.Json.Nodes;
using static Telltale.Tests.Shared.TeamTime;

namespace Telltale.Pipeline.Tests.Harness;

/// <summary>
/// Fixtures for the first-commit evidence (GLOSSARY: First attributed PR commit), defined once for every test
/// class about it: the setting that turns it on, and the spec's defining case. All of it is invented: the
/// issue, the pull requests, their branches and their commits.
/// </summary>
public static class FirstCommitScenarios
{
    /// <summary>The abandoned first attempt of the defining case, and the pull request that was merged.</summary>
    public const int FirstAttempt = 7301;
    public const int Merged = 7302;

    /// <summary>The moment the issue of the defining case is delivered: Friday 9 January 2026 at 15:00, 27 hours after its first entry into a work status.</summary>
    public static readonly DateTimeOffset DefiningDelivery = Local(2026, 1, 9, 15);

    /// <summary>The section's heading in a report.</summary>
    public const string Heading = "## First commit evidence";

    /// <summary>The head of the section's second table, of the issues delivered between sprints.</summary>
    public const string BetweenSprintsTableHead =
        "| Delivered between sprints, in the whole store | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created | First commit after the delivery | Work observed by a known date |\n"
        + "| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |\n";

    /// <summary>The line under the tables that says what the second table is of.</summary>
    public const string BetweenSprintsExplained =
        "- The second table is of the issues delivered between sprint windows, in the whole store: they are in no sprint's rows, and the table is the same in every sprint's report.\n";

    /// <summary>The line on the second table while a row of it has an issue and does not rest on sources that were all read: the table of what was read says which, for that table's own column.</summary>
    public const string BetweenSprintsSourcesNotAllRead =
        "- The sources of this evidence were not all read for the issues delivered between sprints: the table under \"What was read\" says which, and why. "
        + "So a number in the second table may be short of what the sources have, and \"not known\" stands in it where the store holds nothing: that is not a count of zero. "
        + "In that table an issue's first pull request is the first one that was collected and matched to it, which need not be the first it had.\n";

    /// <summary>What the sprint's offset line ends with: what the offset is, and that a missing time is never filled in.</summary>
    public const string OffsetExplained =
        "The offset is the first commit time minus the first entry into a work status, in elapsed hours: a negative offset means the commit is the earlier of the two. "
        + "An issue has an offset only when both times are there to compare: a missing one is never filled in from the other.\n";

    /// <summary>
    /// Turns the evidence on (<c>firstCommitEvidence</c>, owner decision D117) with no issue type left out,
    /// or with the types given.
    /// </summary>
    public static void TurnOn(PipelineHarness pipeline, params string[] excludedIssueTypeIds) =>
        pipeline.Config["firstCommitEvidence"] = new JsonObject { ["excludedIssueTypeIds"] = new JsonArray([.. excludedIssueTypeIds.Select(id => (JsonNode?)id)]) };

    /// <summary>A commit SHA no real repository has: forty hexadecimal digits that end in <paramref name="number"/>.</summary>
    public static string Sha(int number) => "5ad0" + number.ToString("x36", CultureInfo.InvariantCulture);

    /// <summary>
    /// The spec's defining case, in sprint 41 (Monday 5 January 2026 to Monday the 19th), with the evidence
    /// turned on, Development listed for brief visits (five minutes) and a synthetic GitHub.
    /// <list type="bullet">
    /// <item>FAKE-1 is created on Tuesday the 6th at 09:00, first enters Development on Thursday the 8th at
    /// noon and leaves it twenty seconds later, and is delivered on Friday the 9th at 15:00.</item>
    /// <item>Pull request 7301 is opened on Tuesday at 10:00 from a branch that holds the issue's key, and is
    /// closed without a merge on Wednesday at 16:00. It has three commits. The earliest was written on Monday
    /// the 5th at noon, before the issue existed, and is the last one the list gives. No committer time is the
    /// earliest author time: one commit was committed on Sunday the 4th, and the Monday commit on Tuesday.</item>
    /// <item>Pull request 7302 is opened on Wednesday at 11:00 from another branch with the key, has one
    /// commit, written on Wednesday at 10:00, and is merged on Thursday at 17:00.</item>
    /// </list>
    /// So the first commit of the issue is Monday noon, 72 hours before its first entry into a work status.
    /// </summary>
    public static FakeGitHub AddDefiningCase(PipelineHarness pipeline)
    {
        var github = AddDefiningIssue(pipeline);
        github.AddPullRequest(FirstAttempt, Accounts.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-first-attempt")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 9, 30), committed: Local(2026, 1, 4, 12))
            .Commit(Sha(2), authored: Local(2026, 1, 6, 9, 45))
            .Commit(Sha(3), authored: Local(2026, 1, 5, 12), committed: Local(2026, 1, 6, 9, 50))
            .Closed(Local(2026, 1, 7, 16));
        github.AddPullRequest(Merged, Accounts.AuthorTwo, Local(2026, 1, 7, 11)).OnBranch("feature/FAKE-1-second-attempt")
            .Commit(Sha(4), authored: Local(2026, 1, 7, 10))
            .Merged(Local(2026, 1, 8, 17));
        return github;
    }

    /// <summary>
    /// The defining case with its two pull requests on Azure DevOps and no GitHub: the same issue, the same
    /// openings, branches and commits as <see cref="AddDefiningCase"/>. Pull request 7301 is abandoned where
    /// GitHub's is closed without a merge, and 7302 is completed where GitHub's is merged. Neither has a
    /// thread: nobody reviewed them.
    /// </summary>
    public static FakeAdo AddDefiningCaseOnAzureDevOps(PipelineHarness pipeline)
    {
        AddDefiningIssueWithoutAHost(pipeline);
        var ado = FakeAdo.For(pipeline);

        ado.AddPullRequest(FirstAttempt, AdoIdentities.AuthorOne, Local(2026, 1, 6, 10)).OnBranch("feature/FAKE-1-first-attempt")
            .Commit(Sha(1), authored: Local(2026, 1, 6, 9, 30), committed: Local(2026, 1, 4, 12))
            .Commit(Sha(2), authored: Local(2026, 1, 6, 9, 45))
            .Commit(Sha(3), authored: Local(2026, 1, 5, 12), committed: Local(2026, 1, 6, 9, 50))
            .Abandoned(Local(2026, 1, 7, 16));
        ado.AddPullRequest(Merged, AdoIdentities.AuthorTwo, Local(2026, 1, 7, 11)).OnBranch("feature/FAKE-1-second-attempt")
            .Commit(Sha(4), authored: Local(2026, 1, 7, 10))
            .Completed(Local(2026, 1, 8, 17));
        return ado;
    }

    /// <summary>
    /// The issue of the defining case without its pull requests, for a test that gives it its own: sprint 41,
    /// the evidence turned on, Development listed for brief visits (five minutes), a synthetic GitHub, and
    /// FAKE-1, created on Tuesday the 6th at 09:00, in Development on Thursday the 8th at noon for twenty
    /// seconds and delivered on Friday the 9th at 15:00 (<see cref="DefiningDelivery"/>).
    /// </summary>
    public static FakeGitHub AddDefiningIssue(PipelineHarness pipeline)
    {
        AddDefiningIssueWithoutAHost(pipeline);
        return FakeGitHub.For(pipeline);
    }

    /// <summary>
    /// The issue of the defining case and what its reading needs, with no pull request host: sprint 41,
    /// Development listed for brief visits (five minutes), the evidence turned on, and FAKE-1, created on
    /// Tuesday the 6th at 09:00, in Development from Thursday the 8th at noon for twenty seconds, and
    /// delivered on Friday the 9th at 15:00 (<see cref="DefiningDelivery"/>). A test that reads another
    /// host than GitHub, or both, adds its hosts itself.
    /// </summary>
    public static void AddDefiningIssueWithoutAHost(PipelineHarness pipeline)
    {
        pipeline.Jira.AddSprint41();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 6, 9)).AssignedTo(People.One).Estimated(3).InSprints(41)
            .Moved(Local(2026, 1, 8, 12), Workflow.Development)
            .Moved(Local(2026, 1, 8, 12).AddSeconds(20), Workflow.Review)
            .Moved(DefiningDelivery, Workflow.Done);
    }

    /// <summary>
    /// An issue whose cycle starts with a brief visit, as the defining case's does: created on Tuesday 6
    /// January 2026 at 09:00, in Development for twenty seconds from <paramref name="firstWorkEntry"/>, then
    /// in Review until it is delivered at <paramref name="delivered"/>. Its Sprint field lists sprint 41;
    /// which sprint it is delivered in is a matter of the delivery moment alone. Development has to be listed
    /// for brief visits, as <see cref="AddDefiningCase"/> lists it.
    /// </summary>
    public static FakeIssue AddIssueWithABriefStart(PipelineHarness pipeline, string key, DateTimeOffset firstWorkEntry, DateTimeOffset delivered) =>
        pipeline.Jira.AddIssue(key, Local(2026, 1, 6, 9)).AssignedTo(People.One).InSprints(41)
            .Moved(firstWorkEntry, Workflow.Development)
            .Moved(firstWorkEntry.AddSeconds(20), Workflow.Review)
            .Moved(delivered, Workflow.Done);

    /// <summary>
    /// An issue delivered between sprints, whose cycle starts with a brief visit: it enters Development on
    /// Friday 16 January 2026 at noon and is done on Monday the 19th at 10:15, after sprint 41 was completed
    /// (10:00) and before sprint 42 started (10:30). Both sprints have to be there as
    /// <see cref="FakeJira.AddSprint41"/> and <see cref="FakeJira.AddSprint42"/> give them, and Development
    /// listed for brief visits. Its delivery is in no sprint's window, so it is in no sprint's rows.
    /// </summary>
    public static FakeIssue AddIssueDeliveredBetweenSprints(PipelineHarness pipeline, string key) =>
        AddIssueWithABriefStart(pipeline, key, firstWorkEntry: Local(2026, 1, 16, 12), delivered: Local(2026, 1, 19, 10, 15));

    /// <summary>
    /// An issue of the type <see cref="FakeIssueType.Spike"/>, which a test leaves out of the evidence by
    /// turning the setting on with that type's ID (<see cref="TurnOn"/>). But for its type it is an issue
    /// whose cycle starts with a brief visit (<see cref="AddIssueWithABriefStart"/>).
    /// </summary>
    public static FakeIssue AddIssueOfAnExcludedType(PipelineHarness pipeline, string key, DateTimeOffset firstWorkEntry, DateTimeOffset delivered) =>
        AddIssueWithABriefStart(pipeline, key, firstWorkEntry, delivered).OfType(FakeIssueType.Spike);

    /// <summary>
    /// A pull request with one commit, opened from a branch that holds <paramref name="key"/> and no other
    /// key: it is the issue's, and the commit's author time is the earliest of its history.
    /// </summary>
    public static FakePullRequest AddPullRequestWithOneCommit(FakeGitHub github, int number, string key, DateTimeOffset opened, DateTimeOffset authored) =>
        github.AddPullRequest(number, Accounts.AuthorOne, opened).OnBranch($"feature/{key}-work").Commit(Sha(number), authored);

    /// <summary>The report's first-commit section, from its heading to the line before the method note; empty when the report has none.</summary>
    public static string SectionOf(string report)
    {
        var start = report.IndexOf("\n" + Heading + "\n", StringComparison.Ordinal);
        return start < 0 ? "" : report[(start + 1)..report.IndexOf("\n## Method\n", start, StringComparison.Ordinal)];
    }
}
