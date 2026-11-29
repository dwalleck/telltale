using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.FirstCommitScenarios;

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

    /// <summary>The section of the defining case, whole.</summary>
    private const string SectionOfTheDefiningCase =
        """
        ## First commit evidence

        | Delivered in this sprint | Issues | With an attributed pull request | With one opened by the delivery | With a first commit time | First commit before the issue was created |
        | --- | ---: | ---: | ---: | ---: | ---: |
        | All issues | 1 | 1 | 1 | 1 | 1 |
        | Cycle starts with a brief visit | 1 | 1 | 1 | 1 | 1 |

        - Offset for the issues whose cycle starts with a brief visit: 1 has both a first commit time and a first entry into a work status, and the median offset is -72.0 hours. The offset is the first commit time minus that first entry, in elapsed hours: a negative offset means the commit is the earlier of the two.
        - An issue's pull requests are those of the configured repositories whose source branch name holds the issue's key and no other issue's. Of those opened by the moment the issue was delivered, the one opened first gives the first commit time: the earliest author time in its commit history, whether it was merged or closed without a merge since, or is still open. A pull request opened later never replaces it.
        - A first commit time before the issue was created is kept as it is, and is counted in the last column: it is not moved to the creation time.
        - This stands beside the Jira figures above and changes none of them. The first entry into a work status is the one Jira recorded, also for an issue whose cycle time is left out because its cycle starts with a brief visit.
        - A commit time says that work existed by that moment, not how much effort it took. No figure here is reported per person.

        """;

    [Test]
    public async Task The_abandoned_first_attempt_gives_the_first_commit_time_and_the_report_sets_it_72_hours_before_the_first_work_status_entry()
    {
        await using var pipeline = new PipelineHarness();
        AddDefiningCase(pipeline);

        await pipeline.RunAllAsync(["run", "--sprint", "41"]);

        // One issue, covered, in both populations. The pair and its offset are given for the brief-start subset alone (owner decision D125).
        await Assert.That((await pipeline.QueryAsync<(string, long, long?, long?, long?, long?, long?, double?, string)>(Coverage)).ToArray()).IsEquivalentTo(new (string, long, long?, long?, long?, long?, long?, double?, string)[]
        {
            ("delivered", 1, 1, 1, 1, 1, null, null, "complete"),
            ("brief start", 1, 1, 1, 1, 1, 1, -72d, "complete"),
        });
        await Assert.That(SectionOf(await pipeline.ReadReportAsync(41))).IsEqualTo(SectionOfTheDefiningCase.ReplaceLineEndings("\n"));
    }
}
