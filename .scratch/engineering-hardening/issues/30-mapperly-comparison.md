# Can Mapperly simplify internal SQLite row mappings without losing explicit conversions?

Type: prototype
Blocked by: 12, 20, 38

## Question

Compare today's explicit projections in [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) with Mapperly for representative internal database rows only. Use the same nullable issue and wide PR examples as [the Dapper read-side comparison](38-dapper-read-mapping.md). Compare Mapperly against the strongest existing-dependency option, not just today's code. Distinguish SQL-to-row materialization from row-to-domain construction. Show which private row types, conversions, diagnostics or duplication a generator actually removes and whether it keeps persistence concerns out of domain types. Never auto-map external payloads or widen a reporting interface. Keep [storage responsibilities](20-storage-interfaces.md#answer) and D183's write decision separate.

Model the mappings with synthetic fixtures and versioned primary sources. Show what remains handwritten for `StoredTime` UTC milliseconds, nulls, numeric flags and domain invariants. What happens when a source or destination member is added, renamed or omitted, or a conversion is missing? Compare required-member diagnostics, reviewability and .NET 11/C# 15 build and generated-code exposure. Distinguish modeled behavior from observed compiler output.

No installation during planning. Identify an executable candidate trial, negative compilation cases, value and output parity, maintenance benefit and a route back under [D177](12-dependency-policy.md#answer). Recommend adoption only conditionally, retention of explicit projections, or deferral with a trigger.
