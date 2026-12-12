# Which test plumbing would a package actually remove?

Type: grilling
Status: resolved
Blocked by: None

## Question

Decide independently whether approved-output snapshots, Markdown parsing or HTTP mocking improve the current TUnit suite. `ReportText` and whole-report literals pin explanatory text; `SprintSummaryTests.CellsOf` splits Markdown. The harness runs real commands and SQLite against synthetic hosts. Preserve that seam, explicit metric expectations, privacy scans and the requirement to see a new guard test fail.

Compare Verify.TUnit with existing literals or ordinary checked-in Markdown fixtures. The review found Verify.TUnit 33.9.0 required TUnit.Core 1.90.6 versus the repository's 1.83.8; 33.3.4 declared a lower minimum, not proof of compatibility. Recheck package metadata before adoption. Consider Markdig for structural assertions only; it does not replace escaping or byte checks. Assess LF, trailing newline, culture, approval mistakes, synthetic-only received files and CI review.

Compare RichardSzalay.MockHttp with `StubHttpHandler` for conditional overrides, repeating last responses, unmatched calls, request capture, concurrency and order independence. The host fakes model actual host shapes and are not candidates for replacement. Specify what would be removed, how to prove one changed output is detected and when migration churn justifies keeping the status quo.

## Answer

**Owner decision D187, 2026-12-12.** Compare three candidates independently. Model representative synthetic cases against versioned primary sources during planning. Require executable verification and [D177 release checks](12-dependency-policy.md#answer) before adopting any candidate. No package or upgrade is approved.

### Evidence and choices

- [ReportText](../../../tests/Telltale.Pipeline.Tests/Harness/ReportText.cs) shares fixed wording while independent whole-report literals can disagree with it. [Compare Verify.TUnit](33-verify-comparison.md) against both literals and plain reviewed Markdown fixtures. Evaluate a joint TUnit upgrade, not just an older Verify version. Recheck package metadata; the review's version observations do not establish compatibility. Verify both test projects, Microsoft Testing Platform discovery and execution, existing assertions and [SeedStore](../../../eng/SeedStore/SeedStore.csproj), which references the pipeline tests.
- [SprintSummaryTests.CellsOf](../../../tests/Telltale.Pipeline.Tests/SprintSummaryTests.cs) splits lines and expects one matching first cell. [Compare Markdig](34-markdig-comparison.md) for structural checks only. A parser may help with escaping and duplicate labels but still needs section and row selection. It cannot replace byte checks or prove the production renderer escaped text correctly.
- [StubHttpHandler](../../../tests/Telltale.Pipeline.Tests/Harness/StubHttpHandler.cs) supports conditional route overrides, response sequences, repeating last responses, finite overrides and synchronized capture. Its use across 43 test files makes migration cost material. [Compare MockHttp](35-mockhttp-comparison.md) for that plumbing only, not the host fakes. Retain real commands, SQLite and synthetic host behavior. Require unmatched calls to fail, independent calls not to depend on global order, and equivalent request capture and concurrency behavior.

### Common acceptance rules

[PipelineHarness](../../../tests/Telltale.Pipeline.Tests/Harness/PipelineHarness.cs) normalizes line endings when reading text. For both whole documents compare actual UTF-8 bytes without BOM, including LF endings and final newline. Use fixed synthetic time, exercise alternate cultures and control fixture checkout line endings. Do not normalize away differences. Retain explicit metric expectations, privacy scans and [proof that guard tests fail when the rule is removed](../../../reference/CODING_STANDARDS.md).

Demonstrate failure against the old expectation before approving a changed output. Require a human-reviewed diff; no CI auto-approval. Keep received files and generated differences private and synthetic. Reject migration if it merely moves complexity into wrappers or weakens fault detection. Revisit a retained approach when concrete maintenance costs or missed defects change the trade-off. No installation, test changes or package trials occurred in this decision.
