---
id: final-m6
status: active
project: Pipeline
filter: '/*/*/WhatWasReadTests/*'
file: src/Telltale.Reporting/SprintReport.cs
expectedMatches: 1
find: |-
  (true, true) => ("the third and the fourth table", "in them"),
replace: |-
  (true, true) => ("the third table", "in it"),
---
# final-m6: the line on commits that are not held names the third table alone where both tables have such an issue

Claim (known before the final review, item 3): where an issue of the sprint and an issue delivered between
sprints both have commits that are not held, the line under the third and the fourth table names both.
`WhatWasReadTests.While_the_commits_are_not_held_for_an_issue_of_the_sprint_and_one_delivered_between_sprints_the_line_names_both_tables`
pins it; it passed when first run, since the wording was built by ticket 08, so this mutation is its proof.
- Verified 2026-11-29 at 3252510: red, 1 failed of 18 (Pipeline, filter /*/*/WhatWasReadTests/*); restored.
- Verified 2026-11-30 at 0d942cc: red, 1 failed of 18 (Pipeline, filter /*/*/WhatWasReadTests/*); restored.
