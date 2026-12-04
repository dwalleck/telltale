# 01: A one-table summary per sprint

**What to build:** Beside each sprint report, a summary file with one table: the board's work statuses and cycle time as rows, their median and p85 in business days as columns, and each figure's difference from the baseline. No notes or commentary: just the numbers. The full report does not change.

**Blocked by:** None.

**Status:** resolved

## Why

The owner's manager asked for a simpler view per sprint. The owner decided its content on 2026-12-03 (D164 to D167 in `docs/decisions.md`, section "Sprint summary").

## What it looks like

Made-up numbers, for a sprint named "Sprint 41" with baseline sprints configured:

```markdown
# Sprint 41

| Status | Median business days | Median vs baseline | P85 business days | P85 vs baseline |
| --- | --- | --- | --- | --- |
| Development | 2.0 | +11% | 4.5 | -6% |
| Review | 0.8 | -20% | 2.1 | +5% |
| QE | 1.0 | 0% | 3.0 | +25% |
| Cycle time | 4.5 | +7% | 9.0 | -10% |
```

## Acceptance criteria

- [x] `report` and `run` write `reports/sprint-<id>-summary.md` beside `reports/sprint-<id>.md`, every time, for the same sprint (D164). Its heading is the sprint's name as the board has it, then the table. Nothing else: no notes, no method, no footer.
- [x] The rows are the board's statuses with the role `work`, in board order, named as the board names them, then a row named `Cycle time` (D165).
- [x] The columns are the median and the p85 in business days, to one decimal, as the full report shows durations (D165).
- [x] A status's figures are those of the full report's time in status table for the same sprint and treatment: the same median, and the p85 of the same issues. The p85 is exposed in `time_in_status_per_sprint`, and the baseline's in `baseline_time_in_status`.
- [x] The cycle time row is one figure over all of the sprint's delivered issues that have a cycle time, not by point bucket; its baseline is one figure over all delivered issues of the baseline sprints (D166). It is exposed in a metric view that `query` can read, and changes no existing view's rows.
- [x] The figures use the brief-visit treatment the store was derived with, as the full report does (D167).
- [x] With baseline sprints configured, each figure has a difference from the baseline: (sprint - baseline) / baseline, as a signed whole percent computed from the unrounded figures, `+` meaning more days than the baseline.
- [x] Defaults (root's, D164 to D167 leave them open; they stand unless the owner changes them):
  - a figure with no data (a work status no issue passed through, a sprint with no delivered issue) reads `none`;
  - a difference whose baseline is 0 or has no data reads `none`;
  - with no baseline sprints configured, the two difference columns are left out;
  - a difference that rounds to zero reads `0%`, never `-0%` or `+0%`.
- [x] The full report, every existing metric view's rows, every Jira figure and both brief-visit treatments are unchanged; the existing tests that pin them still pass unchanged, apart from tests that list the files a command writes or the metric views.
- [x] Tests that were red first, through the CLI in process: a sprint with baseline; without baseline; a status with no issue; a zero baseline; a negative, zero and positive difference; both treatments, with a brief-start issue that the treatment leaves out; and the summary's figures equal to the full report's for the same sprint. README and code map say what the summary is and where it is written.
- [x] Tests use TUnit; all fixtures are synthetic.

## Comments

### 2026-12-03 — Built

Built on branch `feat/sprint-summary`, cut from `main` at `e7df1f0`: commits `aa60d6f` (the summary, the views and the SQL), `8492f44` (README and code map), `708ba55`, `9f4cd53`, `550ddb7` (guard tests and mutation records); after the review `81f82c6`, `7a7f071`, `ba073a8`, `4734dbd`, `6061246`, `ad5932f`. Full check at `ad5932f`: build with no warnings, Core 350 passed, Pipeline 1677 passed, format, line endings and SQL line endings pass. A store needs one `derive` after the upgrade.

**How the criteria were met**

- `report` and `run` write `reports/sprint-<id>-summary.md` beside the report, every time (D164). Both files are written to temporary files and then put in place; a file in the way that cannot be replaced stops the command before either is written, and the messages say which file was written on every path.
- The rows are the work statuses in configuration order, as the full report's time in status table names them, then `Cycle time` (D165, D168). Median and p85 in business days to one decimal.
- The p85 per status is exposed as the last column of `time_in_status_per_sprint` and `baseline_time_in_status`. Cycle time over all of the sprint's delivered issues, and over the baseline sprints', is a measure of its own in the derived figures and two new metric views; a guard test shows no per-bucket figure changed (D166).
- The figures use the treatment the store was derived with (D167). A test reads both files and shows the summary's figures equal the full report's under both treatments.
- The difference from the baseline is a signed whole percent from the unrounded figures, half away from zero; `0%` is never signed; `none` for a zero or missing baseline and for a sprint with no data; the columns are left out with no baseline sprints.
- The full report and every existing view are unchanged: the implementer and the reviewer each built the tool before and after the change and compared the output on seeded stores (two and three stores); only the summary, the new views and a second `Wrote` line differ.
- Tests: `SprintSummaryTests`, through the CLI, each red first or proved by a mutation record.

**Existing assertions changed.** `SeparateCommandsTests` (four file lists), `MetricViews.All` (three new views), and the list of internal duration measures in `TimeInStatusTableTests`, which gains the new measure; the owner accepted the last (D168).

**Review.** The ticket review (medium) found 8 points, all low or nit: five were fixed; the changed internal test, a missing commit trailer on `9f4cd53`, and a work status named "Cycle time" were left by the owner's word.

**Mutation records.** 01-m1 to 01-m19, all red; jira-flow-report fin-m2 re-pointed (a method's visibility).

**Decisions:** D164 to D168.
