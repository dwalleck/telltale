# Can RichardSzalay.MockHttp replace the HTTP stub without recreating it in wrappers?

Type: prototype
Blocked by: 12, 23

## Question

Compare [StubHttpHandler](../../../tests/Telltale.Pipeline.Tests/Harness/StubHttpHandler.cs) with RichardSzalay.MockHttp using versioned primary sources and representative synthetic traces under [the test tooling decision](23-test-tools.md#answer). Show what routing and sequencing code would disappear, what remains in adapters, how many callers would change and whether migration is worth it. Keep the real commands, SQLite, fake clock and Jira, GitHub and Azure DevOps fakes, including their actual response shapes.

Exercise conditional overrides ahead of default routes, finite AnswerNext overrides that fall back, per-route last-response repetition, unmatched calls that fail without network fallback, cancellation and concurrent requests. Capture method, authority, path, query, headers and body without leaking markers in diagnostics. Preserve per-route sequencing without requiring a global order across independent requests. Show a wrong destination or extra retry that must fail, not merely a satisfied mock expectation.

Distinguish source-based predictions from observed results. No package installation during planning. Specify the executable parity trial, concurrency and negative cases, failure diagnostics, rollout cost and route back under [D177](12-dependency-policy.md#answer). Mock behavior cannot prove production handler behavior.
