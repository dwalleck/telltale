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

    /// <summary>The section's heading in a report.</summary>
    public const string Heading = "## First commit evidence";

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
        AddDefiningIssue(pipeline);
        var github = FakeGitHub.For(pipeline);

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
        AddDefiningIssue(pipeline);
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
    /// The issue of the defining case and what its reading needs, whichever host its pull requests are on,
    /// and no host: sprint 41, Development listed for brief visits (five minutes), the evidence turned on,
    /// and FAKE-1, created on Tuesday the 6th at 09:00, in Development from Thursday the 8th at noon for
    /// twenty seconds, and delivered on Friday the 9th at 15:00.
    /// </summary>
    public static void AddDefiningIssue(PipelineHarness pipeline)
    {
        pipeline.Jira.AddSprint41();
        pipeline.Config["briefVisitThresholds"] = new JsonObject { [Workflow.Development.Id] = 5 };
        TurnOn(pipeline);
        pipeline.Jira.AddIssue("FAKE-1", Local(2026, 1, 6, 9)).AssignedTo(People.One).Estimated(3).InSprints(41)
            .Moved(Local(2026, 1, 8, 12), Workflow.Development)
            .Moved(Local(2026, 1, 8, 12).AddSeconds(20), Workflow.Review)
            .Moved(Local(2026, 1, 9, 15), Workflow.Done);
    }

    /// <summary>The report's first-commit section, from its heading to the line before the method note; empty when the report has none.</summary>
    public static string SectionOf(string report)
    {
        var start = report.IndexOf("\n" + Heading + "\n", StringComparison.Ordinal);
        return start < 0 ? "" : report[(start + 1)..report.IndexOf("\n## Method\n", start, StringComparison.Ordinal)];
    }
}
