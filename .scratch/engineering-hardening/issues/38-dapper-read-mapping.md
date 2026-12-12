# Can Dapper’s mapping and type-handling capabilities simplify the storage layer without additional dependencies?

Type: prototype
Blocked by: 12, 20

## Question

Dapper already maps SQLite results to private row types in [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs). Which intermediate types and conversions protect domain invariants, and which merely repeat names? Compare the current projections with explicit SQL aliases, constructor mapping and narrowly scoped type handlers using the existing Dapper dependency. A smaller diff is not the goal: identify where storage representation ends, who validates the facts and what a future domain change requires.

Use the same synthetic nullable issue and wide PR rows as [the Mapperly comparison](30-mapperly-comparison.md), including timestamps with and without values, flags, missing columns, renamed members, incompatible types and malformed stored values. Compare a metric row where SQL null has distinct meanings under [D180](16-measurement-coverage.md#answer). Show which defects are rejected and which silently become defaults. Preserve explicit `StoredTime` UTC millisecond semantics and domain construction rules. Never map external payloads directly into stored facts or expose storage details to renderers.

Investigate process-wide registration, existing underscore matching, handler precedence, cached mappings, parameter writes, parallel test isolation and effects on unrelated queries. Contrast local conversions with any global handler. Keep the [guarded owner SQL and typed metric reader](20-storage-interfaces.md#answer) distinct. Hand off streaming, buffering and ordered digest costs to [the digest comparison](29-raw-digest-cost.md), and generated write binding to [the prepared-command comparison](37-prepared-binding.md).

Use versioned primary evidence and synthetic examples only. No new dependencies or production changes. Record remaining custom code, change locality, failure diagnostics, testability, operational cost and a route back. Give Mapperly a concrete existing-dependency baseline and identify which gaps, if any, justify a generator under [D177](12-dependency-policy.md#answer). Distinguish modeled claims from executable evidence and specify parity checks for stored values, digest, view results and both report files.
