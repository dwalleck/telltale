# 01: A one-table summary per sprint

**What to build:** Beside each sprint report, a summary file with one table: the board's work statuses and cycle time as rows, their median and p85 in business days as columns, and each figure's difference from the baseline. No notes or commentary: just the numbers. The full report does not change.

**Blocked by:** None.

**Status:** ready-for-agent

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

- [ ] `report` and `run` write `reports/sprint-<id>-summary.md` beside `reports/sprint-<id>.md`, every time, for the same sprint (D164). Its heading is the sprint's name as the board has it, then the table. Nothing else: no notes, no method, no footer.
- [ ] The rows are the board's statuses with the role `work`, in board order, named as the board names them, then a row named `Cycle time` (D165).
- [ ] The columns are the median and the p85 in business days, to one decimal, as the full report shows durations (D165).
- [ ] A status's figures are those of the full report's time in status table for the same sprint and treatment: the same median, and the p85 of the same issues. The p85 is exposed in `time_in_status_per_sprint`, and the baseline's in `baseline_time_in_status`.
- [ ] The cycle time row is one figure over all of the sprint's delivered issues that have a cycle time, not by point bucket; its baseline is one figure over all delivered issues of the baseline sprints (D166). It is exposed in a metric view that `query` can read, and changes no existing view's rows.
- [ ] The figures use the brief-visit treatment the store was derived with, as the full report does (D167).
- [ ] With baseline sprints configured, each figure has a difference from the baseline: (sprint - baseline) / baseline, as a signed whole percent computed from the unrounded figures, `+` meaning more days than the baseline.
- [ ] Defaults (root's, D164 to D167 leave them open; they stand unless the owner changes them):
  - a figure with no data (a work status no issue passed through, a sprint with no delivered issue) reads `none`;
  - a difference whose baseline is 0 or has no data reads `none`;
  - with no baseline sprints configured, the two difference columns are left out;
  - a difference that rounds to zero reads `0%`, never `-0%` or `+0%`.
- [ ] The full report, every existing metric view's rows, every Jira figure and both brief-visit treatments are unchanged; the existing tests that pin them still pass unchanged, apart from tests that list the files a command writes or the metric views.
- [ ] Tests that were red first, through the CLI in process: a sprint with baseline; without baseline; a status with no issue; a zero baseline; a negative, zero and positive difference; both treatments, with a brief-start issue that the treatment leaves out; and the summary's figures equal to the full report's for the same sprint. README and code map say what the summary is and where it is written.
- [ ] Tests use TUnit; all fixtures are synthetic.
