# 01: No figure is withheld for the number of people behind it

**What to build:** The minimum group size is removed from the tool. Every figure a report or `query` shows today with both numbers of `minimumGroupSize` at zero is shown, with the same value, and nothing in the tool's output or configuration mentions the rule any more.

The decision is ADR-0009 (owner decision D115, 2026-11-28). The owner's deployment runs with both checks off and no other team uses the tool, so no figure of any real report changes. What changes is the report's text, the columns `query` returns, the configuration file and the tests.

No result grouped by person is built here. ADR-0009 allows one later, in a spec of its own.

**Blocked by:** None (can start immediately). Build it before `.scratch/first-commit-start` and `.scratch/re-estimated-issues`, which add figures and no longer implement the rule.

**Status:** resolved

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

- [x] Before any code changes, a test pins the reports and the rows of every metric view for the existing scenarios with `minimumGroupSize` at zero and zero. After the removal the same scenarios give the same figures and counts, with no setting in the file
- [x] No view, report or `query` result holds the word `suppressed` or a column whose name contains it
- [x] A sprint, a point bucket, a status row, a brief visit count and a baseline that the default numbers withheld are shown, each with one assignee behind it and with none
- [x] A count of nothing is shown as `0`
- [x] One small baseline sprint no longer withholds the baseline, and neither the console nor the report names a sprint for it
- [x] The pull request figures are what they were, and a report with no pull request host configured differs from before only by the text listed below

Text:

- [x] The report has no line under its heading about the numbers, and its method note has no sentence about the minimum group size, about a bot or a second account counting as a person, or about what a shown figure gives away about a withheld one
- [x] The method note says that person fields are hashed before they are stored and that no person is named. Today only the sentence printed when both checks are off says the first, and it goes with the rule
- [x] `query`'s help text no longer says that opening the database file elsewhere bypasses the rule

The setting:

- [x] A file with `minimumGroupSize`, with any value under it, is refused by `run`, `derive`, `report`, `query`, `backfill`, `sync` and `discover` with the same message, and a made-up word typed under the setting is in neither output stream
- [x] `discover` writes a new configuration file without the setting, and a rerun leaves a file without it unchanged
- [x] A store derived by the build before this one asks for a `derive` and for no `backfill`, and says so in a message that is true on that path

The store and people:

- [x] The derived data gains nothing about a person, and no view is grouped by person
- [x] The privacy scans (`PrivacyScan.cs`, the collection tests of each host) and the test that fails on a view column named for a person still run and pass

Documents and records:

- [x] `README.md`, `docs/context/code-map.md` and `docs/context/system-design.md` describe the tool without the rule; the README's "Privacy rules" section gives ADR-0009's rules and loses its sentence that the tool has not caught up, and its "Configuration file" section says the setting was removed and what the tool says of a file that has it
- [x] The glossary's "Minimum group size" entry is deleted, and no other entry speaks of a figure being withheld for it
- [x] The third non-negotiable of `CLAUDE.md` loses its sentence about the code still having the rule
- [x] `docs/decisions.md`: the note at the head of the "Suppression" section says the rule is gone from the code, with this commit
- [ ] A mutation record whose target this change removes is deleted, and `Invoke-Mutations -ValidateOnly` passes over the records that are left (the first half is done; see Comments for the second)
- [x] The commit message says that no metric definition changes and gives the reason for the removal (ADR-0009)
- [x] Every remaining test passes; the commit message lists each test class that was deleted and each assertion that changed
- [x] Tests use TUnit; expected multi-line strings are normalized to LF; all fixtures are synthetic

## Comments

### 2026-11-28 — Built

Built on branch `remove-minimum-group-size`, commit `950740c`, on top of the stance commit `d71bb27`. The commit message lists the deleted test classes and the changed assertions. Full check at that commit: build with no warnings, Core 192 passed, Pipeline 1330 passed, format, line endings and the SQL check pass.

**How each ruling was met**

- *Everything goes.* The views `minimum_group_size` and `sprint_team` are deleted, no view has a `suppressed` column, the record of a rebuild no longer holds the numbers, and `MinimumGroupSize`, `NumbersInForce` and the converter are gone from the code. The report has no line about the numbers and never prints `suppressed`.
- *The old setting is refused.* `TelltaleConfig` keeps the name with a type of its own, `RemovedMinimumGroupSize`, whose reader refuses at the setting's first token: `minimumGroupSize is a setting the tool no longer has, because no figure is withheld for the number of people behind it. Delete it from the file.` `discover` says the same, wrapped as it wraps every refusal of `run`, before it asks Jira anything.
- *Documents with the code.* Done in the same commit.

**The first criterion, read as it was met.** No new pinning test was written. `SuppressionOffTests` already pinned the figures of the scenarios the default numbers withheld, with both numbers at zero, in the report and through `query`. It was converted in place (now `NothingIsWithheldTests`): the setting left its harness, the `suppressed` columns and one line of text left its expectations, and every figure in it passed unchanged against the views without the rule.

**The method note's new line** is `- No person is named in this report, and no figure in it is grouped by person. Person fields are hashed before they are stored.` It is in every report, in place of the paragraphs on the rule and on who counts as an assignee. The sentence "Totals and medians use the same privacy rules" is gone with them.

**One thing the removal showed.** No metric view reads an issue's assignee any more: the checks were the only readers. The hash is still stored (D82), and the first figure grouped by person will be its next reader.

**Mutation records.** 95 records that mutated the rule are deleted. 8 whose logic stays were re-pointed and 2 name a renamed test class; all ten, and 5 new records for this ticket, ran red as expected (commits `aeea402`, `b29613e`, `3c55013`; the five of `jira-flow-report` from a copy, as their verdict lines say).

The unticked half of that criterion: `-ValidateOnly` does not pass over what is left, and did not before this change. 16 records were already broken at `d71bb27`: ten of `jira-flow-report` point at `JiraClient.cs`, which PR 3 removed, so that feature's record set does not load at all; the others are `jira-flow-report` 08-m10, 11-m7, 11-m8 and 12-m19, `brief-status-visits` 01-m10 and `brief-visit-treatment` 05-m13. None is about the minimum group size, so they are left as they were and need a ticket of their own.

**Not done here, on purpose.** No result grouped by person, no person label and no change to what is stored of a person.

### 2026-11-28 — After the review of PR 8

A review of the pull request found one fault and seven smaller points, all confirmed against the code and fixed on the branch.

- **A false claim, corrected.** `query --help`, the README and a comment in `SqliteStore.cs` said the store holds issue keys. It does not (D52, migration `0007`): it holds issue IDs. All three say "issue IDs" now, the README says again that issue keys are not stored, and the test pins the corrected words.
- **`discover` and the setting written twice.** With `minimumGroupSize`, or a key under it, written twice, `discover` said to correct the key, and only then to delete the setting. It now says what `run` says. Three cases in `RemovedMinimumGroupSizeTests`, each seen to fail first.
- **A figure a view does not give stops the report.** The row properties are nullable again, and every count and duration passes through one guard: a row without a figure is refused with a message that names the view, and no file is written. Before, such a row would have printed as `0` or `0.0`. `ReportRefusesAMissingFigureTests`, ten cases, each seen to fail first. A baseline cell still reads `none` for a row the baseline lacks.
- **The method note's line, reworded.** It was `No person is named in this report`, which a sprint or status name can contradict: those are Jira's text and are printed as typed. It now reads `- Person fields are hashed before they are stored, and no figure in this report is grouped by person. Sprint and status names are Jira's text, printed as typed.` The criterion above that asks the note to say "that no person is named" is met in these words and not in its own. The README, the glossary's opening line and a consequence added to ADR-0009 say the same.
- **Smaller.** A leftover sentence in the README's "Minimum group size" section; `docs/decisions.md` pointing at the deleted glossary entry; a dated note at the head of `docs/context/status-duration-quality-handoff.md`, which told its reader to keep the five and three gates; comments that still gave the rule as their reason; D70 and D98, cited by code that stands, moved from "retired whole" to "retired in part"; two unused `using` lines.

`CLAUDE.md` still opens its first non-negotiable with "No names" and says no output "holds a name". That wording is the owner's and was left for the owner: it has the same gap for a name typed into a sprint or status name.
