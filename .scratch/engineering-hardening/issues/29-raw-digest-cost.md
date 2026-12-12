# Can incremental collection avoid rereading and hashing the entire raw store safely?

Type: prototype
Blocked by: 19, 20, 21

## Question

[The SQLite write comparison](19-sqlite-comparison.md#answer) attributed about 259 ms of a 274 ms synthetic incremental Jira store operation to reading raw rows and computing the digest. That is not a production bottleneck measurement. With the [storage interfaces](20-storage-interfaces.md) and [freshness rules](21-freshness.md) settled, is the absolute cost worth changing? Agree on a meaningful improvement before measuring.

Trace `RecordDigestAsync` after Jira, development-link and PR writes separately from collector reads and derive. Compare retaining the full read with a bounded-memory approach that preserves the exact digest and, only if justified, a design reusing unchanged work. Price extra state, transaction duration, invalidation, migration and recovery. Do not substitute a watermark or write counter for content equality, or defer digest updates past independently committed work.

Compare today's buffered Dapper reads with the installed version's supported unbuffered paths and a direct SQLite reader where useful. Trace the full lifetime of the reader, connection and transaction. Show whether `RawData` materialization or JSON serialization recreates a buffer downstream. Separate avoidable duplication from the coherent snapshot required by derive. Check cancellation, disposal and stable ordering, and assess whether a streaming design leaks database concerns into domain calculations. Coordinate row conversion with [Dapper read mapping](38-dapper-read-mapping.md) without requiring either investigation to wait on the other.

Use synthetic data only. Start with the 10,000-issue, 100,000-change fixture on `prototype/dapper-writes` at `7b3a43e`. Include repeated identical writes, no changes, small edits, host and link batches, deletes, failed reads with committed work, cancellation, rollback and a full backfill. Measure elapsed time, allocations, peak memory and repeat variation separately for reads, serialization and hashing, and the complete local workloads. Compare with an independent full recomputation after reopening the store. Check field coverage, fixed ordering, nulls, timestamps, digest equality for equal content, changed content, freshness refusals, publication provenance and unchanged view and report results.

Recommend retaining, changing or deferring with a trigger. State what must be verified on the published Windows host. No production changes, new dependencies or real stores.
