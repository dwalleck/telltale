# Which storage interfaces should callers actually have?

Type: grilling
Status: resolved
Blocked by: None

## Question

Which capabilities should be available to a reporting caller, owner query, collector and derivation? `ITelltaleStore` exposes them together. PR collection reads all raw rows per host; `RecordDigestAsync` reads all of them again per batch. The pure derivation legitimately needs a coherent snapshot. Do not mistake a suspected cost for measured evidence.

Compare the current store with narrower use-specific interfaces on one adapter, host-scoped reads and a separate metric reader. Preserve atomic batches, source/salt checks, watermark advancement, content-based digest equality, partial-read guarantees and D48's guarded SQL. `CopyMetricViewsAsync` materializes views named anywhere in query text; quantify unnecessary work before optimizing. Capability restriction alone is not file protection. A second analytical database would reopen ADR-0002 and require safe publication, freshness and access controls; candidate for deferral until distribution changes.

Assess explicit row projections versus Mapperly with required mappings and custom `StoredTime` conversions; never auto-map host payloads. Compare DbUp with the short existing migration journal, embedded ordering, special VACUUM and legacy compatibility. Record independent dispositions for interfaces, hot reads, writes, mapping and migrations. Allow read-only interface work without making it wait on benchmarks; leave the write-path choice to [package dispositions](25-package-dispositions.md) after the [SQLite comparison](19-sqlite-comparison.md).

## Answer

**Owner decision D184, 2026-12-12.** Keep one SQLite adapter under ADR-0002. Give callers use-specific interfaces, not a generic repository or a second database. Narrow read access independently of benchmarks and package choices. The pipeline coordinates commits; SQLite owns transactions.

### Evidence and interface choices

[ITelltaleStore](../../../src/Telltale.Core/Storage/ITelltaleStore.cs) exposes initialization, raw reads, writes, derivation and both SQL paths together. Keeping it everywhere avoids migration work but gives readers unrelated capabilities. [PullRequestCollection](../../../src/Telltale.Collectors/PullRequests/PullRequestCollection.cs) loads all raw rows per host, while the GitHub and Azure DevOps collectors use host state, PRs, issue keys and commits. [PipelineSteps](../../../src/Telltale.Pipeline/PipelineSteps.cs) also reads the full store for Jira links and derivation. Different callers need different data, not separate databases.

| Caller | What it needs |
| --- | --- |
| Reporting section readers | Typed queries over guarded metric views only. D180/D181 renderers receive validated sections, never a store. Keep freshness and refusal diagnostics outside renderers. |
| Owner SQL | Separate single-statement interface returning column names and rows under the same D48 guard. No raw or derived tables. |
| Core Jira | Watermark, required salt and replacement checks and counts, not arbitrary raw reads or writes. |
| PR and Jira link collectors | A snapshot scoped to the requested host, or relevant issues, sprints, link source, per-kind read state and retained links. Preserve source checks, pending retries, replacement isolation and ordering. Never mistake data omitted from a projection for a verified empty answer. |
| Derivation | One coherent raw snapshot, not independent partial reads. Keep the calculation pure. |
| Pipeline and setup | Coordinate initialization, validation and batch acceptance. Apply D178 to collector outcomes. Keep setup, source checks and derived replacement out of reader interfaces. |
| SQLite adapter | Commit each accepted batch atomically with applicable source and salt checks, deletions, watermark, state and content digest. Preserve earlier independent commits, D178 replacement guarantees and atomic derived rebuilds. No row-at-a-time persistence interface. |

### Separate decisions and verification

- Scope both collector reads. Compare against full-snapshot results with synthetic multi-host and link fixtures, changed sources, unchanged issues, incomplete histories, missing salts and interrupted writes. Inspect rows read, allocations and timing before claiming savings. D183 measured digest work, not collector savings. [Full-store digest cost](29-raw-digest-cost.md) remains separate. Preserve content equality across equivalent histories and rollback on failure.
- Verify restricted callers against their narrow interfaces, then exercise both query paths against SQLite. Compare known view answers, nulls, ordering and output bytes. Confirm raw and derived access refusals, source mismatch handling and freshness checks. Interface restrictions are not file protection. Defer a separate analytical database unless distribution, independent access or measured contention justifies reopening ADR-0002 and addressing publication, freshness and privacy.
- [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) matches view names anywhere in SQL text. None of the 17 current view names contains another, but comments and literals can cause extra copies. [Benchmark materialization](32-view-materialization.md) during planning before optimizing. Keep the guard intact.
- D183's selective write choice remains subject to Windows and release verification. Compare [Mapperly](30-mapperly-comparison.md) for internal projections only and [DbUp](31-dbup-comparison.md) for migration journal compatibility and D174 cleanup separately. Model with versioned evidence now; require executable trials and D177 review before adoption. Keep explicit conversions and the current runner unless the comparisons justify change. No automatic host payload mapping. No production changes or package trials here.
