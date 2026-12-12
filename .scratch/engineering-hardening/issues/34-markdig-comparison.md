# Does Markdig improve structural report assertions enough to replace manual cell splitting?

Type: prototype
Blocked by: 12, 23

## Question

Compare [SprintSummaryTests.CellsOf](../../../tests/Telltale.Pipeline.Tests/SprintSummaryTests.cs) and focused literal assertions with a Markdig table and heading reader under [the test tooling decision](23-test-tools.md#answer). Use representative synthetic report and summary fragments and versioned primary sources. Show which matching, traversal and disambiguation code each approach needs. Price a new dependency against the current narrow use.

Include escaped pipes and backslashes, duplicate localized status names, a status called Cycle time, headings, adjustment marks, missing cells, changed row order and baseline columns. How does a test identify the correct section and row without assuming a unique label? Demonstrate a structural defect that should fail and a byte change a parser could conceal. Do not use parsing as proof of escaping, exact bytes, metric correctness or privacy.

No installation during planning. Name the required executable trial, parser options and failure cases, maintenance benefit and route back under [D177](12-dependency-policy.md#answer). This decision is independent of Verify.TUnit.
