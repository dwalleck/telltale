# How much work does unnecessary metric-view materialization add?

Type: prototype
Blocked by: 20

## Question

[The storage decision](20-storage-interfaces.md#answer) retains D48's guarded SQL. `CopyMetricViewsAsync` copies a whole view when its name appears anywhere in SQL text. Quantify avoidable work before proposing a change. Agree on a meaningful threshold with the owner before measuring.

Use an isolated synthetic SQLite store and the current guarded path. Compare representative report queries and owner SQL with equivalent queries mentioning unrelated views in comments, literals or aliases. Include repeated and mixed-case names, real joins, a selective sprint filter and a query needing no views. Separate the cost of required copies from false matches. Record selected views, copied rows, elapsed time, repeat variation, allocations, peak memory and any verifiable TEMP spills. Distinguish synthetic worst cases from observed report behavior. Absence of an observed spill does not establish D175 protection.

Keep all existing authorizer, freshness, schema checks and single-statement rules. Verify equivalent answers, ordering, nulls, refusals and report bytes independently. Do not bypass the guard for speed. Recommend retaining the current approach or opening a focused design question only if measured savings justify it. No production changes, real data or new dependencies. This comparison does not gate interface narrowing or package selection.
