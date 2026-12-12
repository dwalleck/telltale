# Can a common measurement vocabulary preserve the meaning of every figure?

Type: prototype
Status: resolved
Blocked by: None

## Question

Use a small synthetic truth table with the owner to compare today's nullable view columns, counts, coverage strings and source states with a typed measurement model. Distinguish complete zero, no eligible sample, partial known count, unavailable figure, stale or kept evidence and an unconfigured source. Are availability, completeness and freshness independent axes rather than one enum?

Test a host read with no waits versus never read, combined waits missing a host, Ops membership unavailable but merge known, a start date straddling a sprint, and a kept Jira link with incomplete commit history. Include unverified Jira link reads or Azure DevOps threads skipped under [How should secrets be provisioned, rotated and recovered?](05-secret-lifecycle.md#answer) (D171). Contrast verified empty answers and independently observed evidence with a read never authorized to proceed. A shared SHA is only a candidate. A row with no issues can still have known zero counts under incomplete coverage (D131). Map details to `pr_timing_per_sprint`, `first_commit_evidence_per_sprint` and report wording, not just illustrative types.

Require identical numbers, nulls, eligibility, baseline and meaning in `query`, reports and summaries. Decide whether a common representation helps, where conversion belongs and what must remain metric-specific. Do not infer coverage from the last command's exit code or introduce group-size rules.

## Answer

**Owner decision D180, 2026-12-12.** Translate SQL cells at the reporting interface into `Known<T>(value)`, `NoSample`, `Unavailable` or `NotApplicable`. Share those meanings, not a universal metric calculation. Preserve existing numbers, nulls, eligibility, baselines, report wording, summary behavior and `query` contracts.

The owner reviewed the [18-case synthetic prototype](../prototypes/measurement-coverage.html), preserved on local branch `prototype/measurement-coverage` at `39aae08` under the same path. It models selected view columns, not a database run. The D171 skip cases are proposed outcomes, not evidence that today's views record why access was skipped.

### What the reporting interface knows

Keeping raw nulls alone leaves each renderer to rediscover the difference between `none` and `not known`. A single status for a whole row loses known values under partial coverage. Instead, a metric-specific reader converts the view's values and context once, before formatting. A missing row for an unconfigured source stays absent. It is not a row of unavailable cells.

- Keep coverage and its metric-specific reason alongside the values. Preserve per-source and per-sprint distinctions, including separate Jira link kinds. Do not use collector success or process exit as a coverage flag.
- Keep evidence provenance separate: an answer retained for an unchanged issue can still support a figure after a failed refresh. Do not infer a new observation from retention.
- Freshness is a prerequisite, not another cell state. [PipelineSteps](../../../src/Telltale.Pipeline/PipelineSteps.cs) guards `query` and reporting against stale derived data. Refuse stale results rather than displaying them as unavailable. Leave pooled baselines, ranking, attribution and eligibility with the metric, not the shared vocabulary.

### Representative truth table

[PR timing](../../../src/Telltale.Storage.Sqlite/Sql/Views/pr_timing_per_sprint.sql) supplies `coverage`, `sample_count` and durations. [SprintReport](../../../src/Telltale.Reporting/SprintReport.cs) interprets them together.

| Evidence | SQL and typed interpretation | Report treatment |
| --- | --- | --- |
| Host read, no waits | `read`, count `Known(0)`, null durations `NoSample` | `0`, `none` |
| Never read, no waits held | `not read`, null count and durations `Unavailable` | `not known`, explain not read yet |
| Observed zero-duration wait | Count 1, duration `Known(0)` | `0.0` days, not `none` |
| Combined with an unread host | `partial`; keep positive known count and figures from pooled waits | Mark partial, not an average of host medians |
| Sprint starts before collection | `partial`; no held waits means null count, not zero | Explain the start-date limitation |
| Ops membership unavailable | `reviews not read` for dependent waits; merge remains independent | Omit affected host review rows and explain; show merge |
| Failed host refresh with an established wait | `failed read` can coexist with known values | Keep the figure and failure label |

[First-commit evidence](../../../src/Telltale.Storage.Sqlite/Sql/Views/first_commit_evidence_per_sprint.sql) and [source rows](../../../src/Telltale.Storage.Sqlite/Sql/Views/first_commit_source_per_sprint.sql) require different rules:

- A kept Jira PR link can have sprint `state = read`, global `source_state = failed read` and `kept_issue_count = 1`. With otherwise complete sources, an attributed PR with truncated history can give one attribution, zero established first times and a missing-history reason. A shared SHA alone counts only as a candidate.
- `issue_count` is known from Jira. With no issues, applicable counts are known zero even under partial coverage (D131). Null pair fields for `delivered` are `NotApplicable`, not unknown; offsets belong to `brief start` only.
- With issues present, verified empty answers can establish zero. A D171 skip is not an empty answer or an attempted refusal. Preserve independently established positive values. Missing Jira commit links affect candidate coverage separately from attribution. Skipped Azure threads do not erase known merges. Explain missing access without inventing an Ops failure. The storage and metric mapping of the skip reason belongs with [metric ownership](22-metric-ownership.md), not a new public SQL state assumed by this prototype.

### Independent verification before adoption

Use synthetic populated stores and independently expected rows for both views and source details. Compare raw `query` columns, nulls, ordering, typed interpretation, full Markdown and [summary](../../../src/Telltale.Reporting/SprintSummary.cs) before and after conversion. Include pooled baselines, zero versus absent observations, unavailable versus inapplicable cells, changed versus unchanged issues, both skipped operations, and stale-data refusal. Vary an unrelated command failure without changing evidence. Keep the summary limited to its existing status and cycle-time figures. No group-size checks. Only the prototype's JavaScript and sample mappings were exercised here; no production changes or .NET verification.
