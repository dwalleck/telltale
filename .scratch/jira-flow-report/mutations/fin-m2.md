---
id: fin-m2
status: active
project: Pipeline
filter: '/*/*/TimeInStatusTableTests/*'
file: src/Telltale.Reporting/SprintReport.cs
expectedMatches: 1
find: |-
  internal static string Days(double days) => days.ToString("F1", CultureInfo.InvariantCulture);
replace: |-
  internal static string Days(double days) => (Math.Truncate(days * 10) / 10).ToString("F1", CultureInfo.InvariantCulture);
---
# fin-m2: a duration is cut to one decimal place instead of rounded

Claim (B14): a median that is not a round number is shown rounded to one decimal place (1.375 reads 1.4). `A_median_that_is_not_a_round_number_is_shown_to_one_decimal_place` passed when written.
- Verified 2026-11-12 at 5c4f1d9: red, 1 failed of 28 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
- Verified 2026-11-12 at 741dd98: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
- Verified 2026-11-12 at b966865: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
- Verified 2026-11-12 at a198e06: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
- Verified 2026-11-12 at cf5da5b: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
- Verified 2026-11-12 at bc92ab3: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
- Re-pointed 2026-11-28 to the code without the minimum group size (ADR-0009); the mutated logic is the same.
- Verified 2026-11-28 at 3c55013: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored. Run from a copy of this record, because this feature's record set does not load while ten of its records point at JiraClient.cs, which PR 3 removed.
- Re-pointed 2026-12-03 (sprint-summary 01): `Days` is internal, so that the sprint summary writes days as the report does; the mutated logic is the same. Run from a copy of this record, as on 2026-11-28.
- Verified 2026-12-03 at 9f4cd53: red, 1 failed of 35 (Pipeline, filter /*/*/TimeInStatusTableTests/*); restored.
