using System.Text.Json.Nodes;
using Telltale.Pipeline.Tests.Harness;
using static Telltale.Pipeline.Tests.Harness.HarnessSteps;

namespace Telltale.Pipeline.Tests;

/// <summary>
/// <c>minimumGroupSize</c> is a setting the tool no longer has (ADR-0009, owner decision D115): no figure is
/// withheld for the number of people behind it. A configuration file that still has the setting is refused,
/// by every command and by <c>discover</c>, with one message that names the setting and says to delete it,
/// and nothing typed under the setting is repeated. <c>discover</c> no longer writes it.
/// </summary>
public class RemovedMinimumGroupSizeTests
{
    /// <summary>A made-up word, typed where a value or a name of the setting would be.</summary>
    private const string Typed = "hunter2-synthetic-word";

    private const string Removed =
        "minimumGroupSize is a setting the tool no longer has, because no figure is withheld for the number of people behind it. Delete it from the file.";

    /// <summary>A rerun with something to change, so the file would be rewritten.</summary>
    private static readonly string[] RerunThatChangesTheTimeZone = ["discover", "--time-zone", "Europe/London"];

    /// <summary>What the file could hold under the setting: the numbers a file was given before, the forms that were refused before, and text that is not the tool's.</summary>
    public static IEnumerable<string> WrittenUnderTheSetting() =>
    [
        """{ "team": 5, "assigneesBehindAFigure": 3 }""",
        """{ "team": 0, "assigneesBehindAFigure": 0 }""",
        "null",
        "false",
        "0",
        "[]",
        "{}",
        $"\"{Typed}\"",
        $$"""{ "{{Typed}}": 1 }""",
        $$"""{ "team": "{{Typed}}", "assigneesBehindAFigure": 3 }""",
    ];

    [Test]
    [MethodDataSource(nameof(WrittenUnderTheSetting))]
    public async Task Every_command_refuses_a_file_that_has_the_setting_with_the_same_message_and_repeats_nothing_typed_under_it(string written)
    {
        string[][] commands = [["run", "--sprint", "41"], ["backfill"], ["sync"], ["derive"], ["report", "--sprint", "41"], ["query", "SELECT 1;"]];
        foreach (var command in commands)
        {
            await using var pipeline = new PipelineHarness();
            pipeline.Jira.AddSprint41();
            pipeline.Config["minimumGroupSize"] = JsonNode.Parse(written);

            var exit = await pipeline.RunAsync(command);

            await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo($"The configuration file {pipeline.ConfigPath} is not valid: {Removed}\n");
            await Assert.That(pipeline.Out.ToString()).IsEmpty();
            await Assert.That(exit).IsEqualTo(1);
            await Assert.That(pipeline.Jira.Handler.Requests.Count).IsEqualTo(0);
            await Assert.That(File.Exists(pipeline.DatabasePath)).IsFalse();
        }
    }

    [Test]
    public async Task The_setting_written_twice_is_refused_with_the_same_message()
    {
        await using var pipeline = new PipelineHarness();
        pipeline.Jira.AddSprint41();
        var config = pipeline.Config.ToJsonString();
        pipeline.RawConfig = config[..^1] + $$""", "minimumGroupSize": { "team": 0, "assigneesBehindAFigure": 0 }, "minimumGroupSize": "{{Typed}}" }""";

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo($"The configuration file {pipeline.ConfigPath} is not valid: {Removed}\n");
        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(pipeline.Jira.Handler.Requests.Count).IsEqualTo(0);
    }

    [Test]
    public async Task A_file_that_never_had_the_setting_is_accepted_and_its_report_is_written()
    {
        await using var pipeline = new PipelineHarness();
        Scenarios.AddSprint41WithFourAssignees(pipeline.Jira);

        var exit = await pipeline.RunAsync("run", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(exit).IsEqualTo(0);
        await Assert.That(await pipeline.ReadReportAsync(41)).Contains("\nDelivered issues: 4\n");
    }

    [Test]
    public async Task The_first_discover_writes_a_file_without_the_setting_and_run_accepts_the_file()
    {
        await using var pipeline = new PipelineHarness();
        Scenarios.AddSprint41WithFourAssignees(pipeline.Jira);

        var discovered = await pipeline.RunWithFilesAsTheyAreAsync(DiscoverTests.FirstDiscover);
        var ran = await pipeline.RunWithFilesAsTheyAreAsync("run", "--sprint", "41");

        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(discovered).IsEqualTo(0);
        await Assert.That(ran).IsEqualTo(0);
        var written = await ReadWrittenConfigAsync(pipeline);
        await Assert.That(written.AsObject().ContainsKey("minimumGroupSize")).IsFalse();
        await Assert.That(await File.ReadAllTextAsync(pipeline.ConfigPath)).DoesNotContain("minimumGroupSize");
    }

    [Test]
    public async Task A_rerun_of_discover_leaves_a_file_without_the_setting_without_it()
    {
        await using var pipeline = new PipelineHarness();
        await DiscoverAsSetupAsync(pipeline, DiscoverTests.FirstDiscover);

        // One rerun with nothing to change, and one that rewrites the file.
        await DiscoverAsSetupAsync(pipeline, ["discover"]);
        await DiscoverAsSetupAsync(pipeline, RerunThatChangesTheTimeZone);

        var written = await ReadWrittenConfigAsync(pipeline);
        await Assert.That(written["timeZone"]!.GetValue<string>()).IsEqualTo("Europe/London");
        await Assert.That(written.AsObject().ContainsKey("minimumGroupSize")).IsFalse();
        await Assert.That(pipeline.Out.ToString()).DoesNotContain("minimumGroupSize");
    }

    [Test]
    [MethodDataSource(nameof(WrittenUnderTheSetting))]
    public async Task A_rerun_of_discover_on_a_file_that_has_the_setting_says_what_run_says_calls_jira_for_none_of_it_and_leaves_the_file_as_it_is(string written)
    {
        await using var pipeline = new PipelineHarness();
        await DiscoverAsSetupAsync(pipeline, DiscoverTests.FirstDiscover);
        await EditWrittenConfigAsync(pipeline, config => config["minimumGroupSize"] = JsonNode.Parse(written));
        var edited = await File.ReadAllTextAsync(pipeline.ConfigPath);
        var requestsBefore = pipeline.Jira.Handler.Requests.Count;
        pipeline.Out.GetStringBuilder().Clear();

        var exit = await pipeline.RunWithFilesAsTheyAreAsync(RerunThatChangesTheTimeZone);
        var ran = await pipeline.RunWithFilesAsTheyAreAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(ran).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"discover did not write {pipeline.ConfigPath}, because run would refuse it: The configuration file {pipeline.ConfigPath} is not valid: {Removed}\n"
            + $"The configuration file {pipeline.ConfigPath} is not valid: {Removed}\n");
        await Assert.That(requestsBefore).IsGreaterThan(0);
        await Assert.That(pipeline.Jira.Handler.Requests.Count).IsEqualTo(requestsBefore);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(pipeline.ConfigPath)).IsEqualTo(edited);
        await Assert.That((await pipeline.ReadAllFilesAsync()).Keys).IsEquivalentTo(["telltale.json"]);
    }

    [Test]
    [Arguments("\"minimumGroupSize\": { \"team\": 5, \"assigneesBehindAFigure\": 3 }, \"minimumGroupSize\": { \"team\": 0, \"assigneesBehindAFigure\": 0 }")]
    [Arguments("\"minimumGroupSize\": { \"team\": 5, \"team\": 4, \"assigneesBehindAFigure\": 3 }")]
    [Arguments("\"minimumGroupSize\": { \"" + Typed + "\": 1, \"" + Typed + "\": 2 }")]
    public async Task A_rerun_of_discover_on_a_file_in_which_the_setting_or_a_key_under_it_is_written_twice_says_what_run_says_and_not_to_correct_the_key(string written)
    {
        // Told to correct the key written twice, the owner would do so and only then be told to delete the setting.
        await using var pipeline = new PipelineHarness();
        await DiscoverAsSetupAsync(pipeline, DiscoverTests.FirstDiscover);
        var discovered = (await File.ReadAllTextAsync(pipeline.ConfigPath)).TrimEnd();
        var edited = discovered[..^1].TrimEnd() + ",\n  " + written + "\n}\n";
        await File.WriteAllTextAsync(pipeline.ConfigPath, edited);
        var requestsBefore = pipeline.Jira.Handler.Requests.Count;
        pipeline.Out.GetStringBuilder().Clear();

        var exit = await pipeline.RunWithFilesAsTheyAreAsync(RerunThatChangesTheTimeZone);
        var ran = await pipeline.RunWithFilesAsTheyAreAsync("run", "--sprint", "41");

        await Assert.That(exit).IsEqualTo(1);
        await Assert.That(ran).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(
            $"discover did not write {pipeline.ConfigPath}, because run would refuse it: The configuration file {pipeline.ConfigPath} is not valid: {Removed}\n"
            + $"The configuration file {pipeline.ConfigPath} is not valid: {Removed}\n");
        await Assert.That(pipeline.Jira.Handler.Requests.Count).IsEqualTo(requestsBefore);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(await File.ReadAllTextAsync(pipeline.ConfigPath)).IsEqualTo(edited);
    }

    [Test]
    public async Task A_store_derived_by_the_build_that_had_the_rule_asks_for_derive_and_no_backfill_and_derive_drops_what_the_rule_left()
    {
        // The store as the build before this one left it: the record of the rebuild holds the two numbers, the
        // views of the rule are there, and the scripts that made them are not this build's.
        await using var pipeline = new PipelineHarness();
        Scenarios.AddSprint41WithFourAssignees(pipeline.Jira);
        await pipeline.RunAllAsync(["backfill"], ["derive"]);
        await pipeline.ExecuteAsync(
            """
            ALTER TABLE run ADD COLUMN minimum_team INTEGER NOT NULL DEFAULT 5;
            ALTER TABLE run ADD COLUMN minimum_assignees_behind_a_figure INTEGER NOT NULL DEFAULT 3;
            CREATE VIEW minimum_group_size AS SELECT minimum_team AS team, minimum_assignees_behind_a_figure AS assignees_behind_a_figure FROM run;
            CREATE VIEW sprint_team AS SELECT sprint_id, 1 AS team_suppressed, 1 AS delivered_suppressed FROM sprint_window;
            INSERT INTO derived_object (name, kind) VALUES ('minimum_group_size', 'view'), ('sprint_team', 'view');
            UPDATE run SET objects_version = 'synthetic-version-with-the-rule';
            """);
        var requestsBefore = pipeline.Jira.Handler.Requests.Count;
        pipeline.Out.GetStringBuilder().Clear();

        var report = await pipeline.RunAsync("report", "--sprint", "41");
        var query = await pipeline.RunAsync("query", "SELECT team_suppressed FROM sprint_team;");

        // Deriving again is all it takes, and each command says so. Nothing is asked of Jira.
        const string DeriveFirst = "The derived data in the store was built by another version of this tool. Run derive first.\n";
        await Assert.That(report).IsEqualTo(1);
        await Assert.That(query).IsEqualTo(1);
        await Assert.That(pipeline.Error.ToString().ReplaceLineEndings("\n")).IsEqualTo(DeriveFirst + DeriveFirst);
        await Assert.That(pipeline.Out.ToString()).IsEmpty();
        await Assert.That(Directory.Exists(pipeline.ReportDirectory)).IsFalse();

        await pipeline.RunAllAsync(["derive"], ["report", "--sprint", "41"]);

        await Assert.That(pipeline.Jira.Handler.Requests.Count).IsEqualTo(requestsBefore);
        await Assert.That(await pipeline.ReadReportAsync(41)).Contains("\nDelivered issues: 4\n");
        var views = await pipeline.QueryAsync<string>("SELECT name FROM sqlite_master WHERE type = 'view' ORDER BY name;");
        await Assert.That(views).DoesNotContain("minimum_group_size");
        await Assert.That(views).DoesNotContain("sprint_team");
        var recorded = await pipeline.QueryAsync<string>("SELECT name FROM pragma_table_info('run') ORDER BY cid;");
        await Assert.That(recorded.Where(column => column.StartsWith("minimum", StringComparison.Ordinal))).IsEmpty();
    }

    /// <summary>A discover that only prepares the test: it must succeed, so a failed setup is reported where it happens.</summary>
    private static async Task DiscoverAsSetupAsync(PipelineHarness pipeline, string[] args)
    {
        var exit = await pipeline.RunWithFilesAsTheyAreAsync(args);

        await Assert.That(pipeline.Error.ToString()).IsEmpty();
        await Assert.That(exit).IsEqualTo(0);
    }
}
