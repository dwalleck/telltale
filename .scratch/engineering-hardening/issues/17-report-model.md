# What should the sprint report and summary share?

Type: grilling
Status: resolved
Blocked by: 08, 16

## Question

Given the [approved facts and source labels](08-data-minimization.md#answer) and [meaning of coverage](16-measurement-coverage.md), where should metric-view reads, validation, coverage explanations, ordering, formatting and paired file writes live? `SprintReport.RenderAsync` mixes SQL, result mapping, eligibility explanations and Markdown. `SprintSummary.RenderAsync` separately reads overlapping facts. They are not interchangeable: the summary includes every work status, P85 and cycle time across all buckets, with differences computed before rounding (D164–D168).

Compare retaining section methods, typed section models and a shared leadership-safe sprint model with presentation-only renderers. Avoid a second metric engine or one huge bag of optional values. Decide what facts may enter this interface so it cannot expose raw facts, person hashes, person labels or unsafe source text. Preserve metric-view-only reads and separate owner SQL. D173 reaffirms D116: use Jira's non-personal sprint and status names, including localized names and renames, without making the text a grouping key. Consider Scriban only if the presentation complexity it removes outweighs a second language and escaping burden.

Identify a first section that can move independently. Prove unchanged bytes for approved fixtures, missing-vs-zero and partial coverage, baseline rounding, summary agreement and truthful paired-write failure behavior. Separate explicitly approved privacy changes from format drift. Confluence and chart rendering are future consumers, not deliverables.

## Answer

**Owner decision D181, 2026-12-12.** Share typed sections of validated, leadership-safe facts. Give the full report and summary separate models and presentation-only C# renderers. Start with time in status. Preserve D164–D168 and the existing paired writer.

### Evidence and design

[SprintReport](../../../src/Telltale.Reporting/SprintReport.cs) interleaves view reads, validation and Markdown. [SprintSummary](../../../src/Telltale.Reporting/SprintSummary.cs) reads the sprint name and overlapping status figures again, but starts with every configured work status rather than observed rows. Keeping the current methods or separate readers for common facts leaves two interpretations to maintain. One large model of optional fields would obscure which facts each output needs. Share only the overlapping sections, not the full report or a rendered table.

- [PipelineSteps](../../../src/Telltale.Pipeline/PipelineSteps.cs) keeps freshness, sprint selection and reportability checks. Its raw lookup to explain a refusal stays outside reporting. Typed readers use metric views only, never operator-supplied SQL. Derivation and views retain eligibility, pooled baselines, ranking and metric calculations.
- Read overlapping facts once for the pair. Readers validate required fields, preserve view ordering and translate cells and coverage reasons under [D180](16-measurement-coverage.md#answer). Keep report validation first: defer summary-only refusals until report checks pass. A report-only caller must not depend on summary-only fields.
- Each model selects and orders its sections. Pass only approved aggregates, interpretation context and safe display labels, never raw records, person hashes or labels, arbitrary query results or unapproved source text. Use stable IDs for matching, not display names. Preserve D116/D173 non-personal sprint and status names, including localization and renames. Escaping is not a privacy check.
- Renderers own wording, formatting, rounding and Markdown escaping, not SQL or coverage decisions. Reuse C# formatting helpers. Defer Scriban until a concrete editable-template need justifies a second language and an escaping and parity comparison under D177. No Confluence or chart work.

### First independent change and verification

Move time in status without migrating other sections. Preserve observed report rows, counts, medians, totals, baseline medians and adjustment marks tied to the footer. The summary lists every configured work status in board order, including absent observations, with median and P85. Keep the summary's all-bucket cycle time separate from the report's point buckets. Compute signed differences from unrounded values using existing decimal conversion and midpoint rules; a missing or zero baseline gives no percentage. A missing observation displays `none` in the summary. A present sprint row missing a required figure is an error, not an absent observation.

Require independent expected values and byte-for-byte comparisons of both Markdown files on approved synthetic fixtures. Include duplicate, localized, renamed and Markdown-sensitive labels, unused statuses, brief-visit adjustments, partial coverage, missing versus zero, pooled baselines and rounding ties. Check agreement only for shared facts. Exercise invalid report and summary rows together to prove refusal order. Verify forbidden markers never enter either output; review any separately authorized privacy change explicitly rather than accepting unrelated formatting drift.

Render both documents before [ReportFiles](../../../src/Telltale.Reporting/ReportFiles.cs) stages or replaces either. Check locked targets, staging failures and failures at each replacement. Precheck refusal leaves both files unchanged. If the report was replaced but the summary was not, confirm each outcome safely and direct the operator to rerun `report`. Do not promise atomic replacement of two files. These are delivery checks; no production changes or tests were performed during planning.
