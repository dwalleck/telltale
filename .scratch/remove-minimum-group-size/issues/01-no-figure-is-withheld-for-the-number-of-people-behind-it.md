# 01: No figure is withheld for the number of people behind it

**What to build:** The minimum group size is removed from the tool. Every figure a report or `query` shows today with both numbers of `minimumGroupSize` at zero is shown, with the same value, and nothing in the tool's output or configuration mentions the rule any more.

The decision is ADR-0009 (owner decision D115, 2026-11-28). The owner's deployment runs with both checks off and no other team uses the tool, so no figure of any real report changes. What changes is the report's text, the columns `query` returns, the configuration file and the tests.

No result grouped by person is built here. ADR-0009 allows one later, in a spec of its own.

**Blocked by:** None (can start immediately). Build it before `.scratch/first-commit-start` and `.scratch/re-estimated-issues`, which add figures and no longer implement the rule.

**Status:** ready-for-agent

## The owner's rulings (2026-11-28)

1. **Everything goes.** The checks in the metric views, the `suppressed` columns, the method note's sentences about the rule, the line under a report's heading, and the tests of the rule.
2. **The old setting is refused.** A configuration file that still has `minimumGroupSize` is refused by every command and by `discover`, with one message. The message names the setting, says it was removed and that no figure is withheld for the number of people behind it, and says to delete it from the file. It prints nothing typed under the setting (D43, D110).
3. **Documents that describe the built tool change in this commit,** not before: `README.md`, `docs/context/code-map.md`, `docs/context/system-design.md`, the glossary's "Minimum group size" entry and the third non-negotiable of `CLAUDE.md`.

## Where the rule is (found 2026-11-28; check before relying on it)

- **Views and derived scripts:** `minimum_group_size.sql`, `sprint_team.sql`, and the checks and `suppressed` columns in the Jira metric views under `Sql/Views`. `sprint_team` is also read by two derived scripts, so find out what else it is for before it goes. `Sql/Derived/run.sql` records the numbers.
- **The setting:** `TelltaleConfig.cs`, `MinimumGroupSize.cs`, `MinimumGroupSizeConverter.cs`, `ConfigFile.cs`, `TelltaleSettings.cs`, `NumbersInForce.cs`, the staleness check in `PipelineSteps.cs`, and what `DiscoverCommand.cs` writes into a new file (D69, D70). `eng/SeedStore/Program.cs` mentions it too.
- **The report:** `SprintReport.cs` has most of it: the word `suppressed`, the numbers in force, the line under the heading, the method note. `BaselineSprintRules.cs` holds the rule that one small sprint withholds the baseline.
- **Tests:** eleven classes are named for the rule (`SuppressionTests`, `SuppressionOffTests`, `OptionalSuppressionTests`, `NumbersInForceTests`, `MinimumGroupSizeStalenessTests`, `OtherMinimumGroupSizeNumbersTests`, `RefusedMinimumGroupSizeTests`, `DiscoverMinimumGroupSizeTests`, `BriefVisitSmallGroupTests`, `BriefVisitsLeftOutSmallGroupTests`, `PullRequestFiguresNotWithheldTests`), and many others assert on it in passing.
- **Mutation records:** 89 records under `.scratch/*/mutations` point at the rule.

## Acceptance criteria

Figures:

- [ ] Before any code changes, a test pins the reports and the rows of every metric view for the existing scenarios with `minimumGroupSize` at zero and zero. After the removal the same scenarios give the same figures and counts, with no setting in the file
- [ ] No view, report or `query` result holds the word `suppressed` or a column whose name contains it
- [ ] A sprint, a point bucket, a status row, a brief visit count and a baseline that the default numbers withheld are shown, each with one assignee behind it and with none
- [ ] A count of nothing is shown as `0`
- [ ] One small baseline sprint no longer withholds the baseline, and neither the console nor the report names a sprint for it
- [ ] The pull request figures are what they were, and a report with no pull request host configured differs from before only by the text listed below

Text:

- [ ] The report has no line under its heading about the numbers, and its method note has no sentence about the minimum group size, about a bot or a second account counting as a person, or about what a shown figure gives away about a withheld one
- [ ] The method note says that person fields are hashed before they are stored and that no person is named. Today only the sentence printed when both checks are off says the first, and it goes with the rule
- [ ] `query`'s help text no longer says that opening the database file elsewhere bypasses the rule

The setting:

- [ ] A file with `minimumGroupSize`, with any value under it, is refused by `run`, `derive`, `report`, `query`, `backfill`, `sync` and `discover` with the same message, and a made-up word typed under the setting is in neither output stream
- [ ] `discover` writes a new configuration file without the setting, and a rerun leaves a file without it unchanged
- [ ] A store derived by the build before this one asks for a `derive` and for no `backfill`, and says so in a message that is true on that path

The store and people:

- [ ] The derived data gains nothing about a person, and no view is grouped by person
- [ ] The privacy scans (`PrivacyScan.cs`, the collection tests of each host) and the test that fails on a view column named for a person still run and pass

Documents and records:

- [ ] `README.md`, `docs/context/code-map.md` and `docs/context/system-design.md` describe the tool without the rule; the README's "Privacy rules" section gives ADR-0009's rules and loses its sentence that the tool has not caught up, and its "Configuration file" section says the setting was removed and what the tool says of a file that has it
- [ ] The glossary's "Minimum group size" entry is deleted, and no other entry speaks of a figure being withheld for it
- [ ] The third non-negotiable of `CLAUDE.md` loses its sentence about the code still having the rule
- [ ] `docs/decisions.md`: the note at the head of the "Suppression" section says the rule is gone from the code, with this commit
- [ ] A mutation record whose target this change removes is deleted, and `Invoke-Mutations -ValidateOnly` passes over the records that are left
- [ ] The commit message says that no metric definition changes and gives the reason for the removal (ADR-0009)
- [ ] Every remaining test passes; the commit message lists each test class that was deleted and each assertion that changed
- [ ] Tests use TUnit; expected multi-line strings are normalized to LF; all fixtures are synthetic

## Comments
