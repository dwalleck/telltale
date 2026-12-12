# How can a new setting reliably invalidate the right results?

Type: grilling
Status: resolved
Blocked by: None

## Question

A figure-changing setting currently spans validation, `DerivedSource`, the run schema, INSERT/SELECT and `PipelineSteps` checks. A missed comparison can accept stale figures. SQL text and module IDs deliberately reject mixed versions, even after some harmless edits. How much duplication can be removed without weakening that guarantee?

Compare the existing explicit record with canonical non-secret inputs grouped by rule or metric, or a manifest with field-level diagnostics. Classify changes needing backfill, sync, derive or rendering only. Distinguish historical as-of time from a setting compared with the clock on every read. Keep raw digest and conservative compiled/SQL checks unless equally safe detection is demonstrated; a manual version alone is not equivalent. Separate current validity from publication history.

Use filled-store cases: changed repository scope, `collectFrom` moving forward, first-commit evidence toggled, holiday and treatment changes, incomplete baseline, no-op reordering and a different compiled version. State when each command must refuse and the right remedy. Decide a first independently verifiable change, including compatibility with an existing run record.

## Answer

**Owner decision D185, 2026-12-12.** Group validated non-secret inputs by the rules they affect, starting with time zone and holidays. Require automated classification of every configuration field, including nested fields. Keep the current run format and conservative validity checks. Move the remaining groups incrementally.

### Evidence and choice

[TelltaleSettings](../../../src/Telltale.Core/Configuration/TelltaleSettings.cs) builds the effective rules and records their inputs. [PipelineSteps](../../../src/Telltale.Pipeline/PipelineSteps.cs) compares individual fields, then the whole `DerivedSource` record. That fallback catches an omitted comparison, not a setting never recorded. [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) also checks the derived and view SQL and the identities of the Core and SQLite modules. Some harmless edits therefore cost a rebuild; the owner accepts that rather than rely on a manual version.

Use one canonical representation per group for comparison and safe diagnostics. Classify changes as collection, derivation, rendering or operational, including combinations. Compare unordered selections canonically, but retain meaningful ordering such as configured status order. Keep the raw content digest and whole-record fallback. A new stored manifest would add migration and compatibility costs without closing the omission gap by itself. [Publication history](18-publication-proof.md#answer) records past generations; it does not authorize reading stale views.

### Filled-store behavior

`report` and `query` refuse stale derived results. `sync` collects but does not derive; `run` performs incremental collection before deriving and reporting, so it cannot bypass a required backfill. All actions remain subject to access, salt, workspace and coverage checks. When changes overlap, identify the first actionable blocker using fixed setting or group names, not values. Recheck after correction; do not promise a derive can repair missing history.

| Change | Decision and remedy |
| --- | --- |
| Incompatible Jira site, board, projects, backfill start or history fields; changed PR source | Refuse `sync`, `run`, `derive`, `report` and `query` against the mismatched scope. Verify access and continuity, then backfill and derive. Preserve D171's proven equivalent gateway distinction and D178's protection against interrupted replacement. |
| Repository selection on the same source | Refuse old figures until derive. Derive may show partial coverage for additions; sync to obtain missing evidence, then derive changed inputs. Confirmed removal also follows D174. |
| `collectFrom` moves forward | Offline commands use recorded coverage, not the new intended cutoff. Next collection applies it to new PRs and still updates older stored PRs. Derive again when recorded inputs change. |
| First-commit evidence enabled with missing issue keys | D123 requires backfill before derive. A sync is not the remedy. Refuse figures until prerequisites and rebuild succeed. |
| Evidence disabled or excluded types changed | Derive for the new selection. Disablement does not promise immediate erasure (D128). |
| Calendar, delivery roles, abandonment rules, brief-visit thresholds or treatment, valid baseline selection | Derive; no collection solely for these changes. Preserve status order. Reordering an unordered set alone does not invalidate results. |
| Baseline missing, unfinished or outside fetched coverage | Refuse derivation and figures. Correct the list or restore required coverage, including an earlier backfill where needed. Never silently reduce the pooled baseline. |
| Raw digest, checked module identity or derived/view SQL differs; incompatible or incomplete run evidence | Refuse offline figures and derive from valid raw data. Do not infer defaults for unknown historical inputs. Backfill only if collection evidence or history requires it. |
| Rendering only | Render again without invalidating figures if checked inputs are unchanged. Operational changes still enforce their own access checks. |
| Clock advances | Keep the recorded as-of time. Do not compare it with the current clock on every read. Preserve the existing derive-time rule for open intervals and the newest observed event, including D127's exclusion of commit author dates. |

### First independent verification

Group calendar inputs without changing the run schema. Round-trip a compatible populated run through the existing columns. Change only the time zone, add a holiday and reorder an unchanged holiday set separately. Verify both offline paths, the suggested remedy, refusal before output, and the figures after a successful rebuild. Isolate settings changes from build-version changes in these fixtures. Exercise old incompatible records, simultaneous blockers, missing keys, partial repository coverage, a stored PR closing before the moved cutoff, baseline gaps, a different compiled version and a clock-only change.

Check the actual configuration shape against the classifications. Demonstrate that an unclassified nested setting fails the check and that omitting a figure-changing input from comparison or persistence is caught by a behavior case. Inspect both streams for safe diagnostics. No production code, schema or tests changed during planning.
