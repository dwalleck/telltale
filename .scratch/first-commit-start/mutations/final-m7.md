---
id: final-m7
status: active
project: Pipeline
filter: '/*/*/FirstCommitByDeliverySprintTests/*'
file: src/Telltale.Reporting/SprintReport.cs
expectedMatches: 1
find: |-
  .Append(sprintRows.Any(row => row.Population == FirstCommitPopulations.BriefStart)
replace: |-
  .Append(sprintRows.Count >= 0
---
# final-m7: the line on types left out names the footer's number of brief starts where the footer has none

Claim (final review, finding 23): the line names the footer's number of delivered issues whose cycle starts with
a brief visit only where the brief starts have a row, which is when the footer has that number. The side with
a row was red first (the pinned sentences changed); the side without one keeps the old words and passed when
first run, so this mutation is its proof.
- Verified 2026-11-29 at 3252510: red, 1 failed of 19 (Pipeline, filter /*/*/FirstCommitByDeliverySprintTests/*); restored.
