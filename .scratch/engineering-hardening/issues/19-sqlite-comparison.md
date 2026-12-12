# Does Dapper simplify writes without an unacceptable backfill cost?

Type: prototype
Status: resolved
Blocked by: None

## Question

Agree on acceptable time and memory trade-offs with the owner before comparing. The review found 35 calls to `ExecuteForEachRowAsync`; SQL placeholders, parameter lists and positional arrays must agree, including a 19-value first-commit row. The helper prepares once and reuses parameters. [Dapper 2.1.89](https://github.com/DapperLib/Dapper/blob/eb47546a408bbf6c178bda4f04dc205bc51ffbfe/Dapper/SqlMapper.Async.cs#L560) reuses a command for sequential enumerable execution but rebuilds parameters. [SQLite provider source](https://github.com/dotnet/dotnet/blob/297acf930fb0f5c07fd4e51d78e521b4ad2e5d1f/src/efcore/src/Microsoft.Data.Sqlite.Core/SqliteCommand.cs#L93) suggests stable SQL can retain preparation. Neither observation is a benchmark.

Plan a throwaway synthetic comparison under equivalent transactions, fixed SQL, versions and machine settings: small status rows, wide nullable facts, a large changelog backfill, incremental sync and derive. Measure elapsed time, allocations and repeat variation. Isolate full raw-data reads and digest costs from write performance. Compare named projections, retained helper and selective use, not just a no-op insert loop.

Verify UTC millisecond text, nulls, numeric flags, ordering, upserts, cancellation, rollback, identical digests, view answers and reports. Record representative trade-offs and what must be rechecked if the provider changes. No real store, new dependency or production refactor for the comparison.

## Answer

**Owner decision D183, 2026-12-12.** Adopt named Dapper projections selectively where they materially simplify mapping and meet the agreed workload limits. Keep prepared parameter reuse for bulk changelog and high-volume derived intervals. Reject a wholesale rewrite. This is a planning choice, subject to [package review](25-package-dispositions.md), D177 and Windows verification, not permission to convert every small batch.

### Evidence

Throwaway branch `prototype/dapper-writes`, commit `7b3a43e`, `eng/WriteProbe/` contains the generator, driver, instructions and synthetic observations. It generated an instrumented sibling of [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) at `31c93dd`, retaining SQL and transaction boundaries. Prepared reused the current helper; broad used sequential named projections at 12 sites, not all 35. Selective changed only issue, sprint, status and first-commit issue inserts. Named assignments replace a parallel list of parameter names and positional values, not the SQL, UTC conversion, null semantics or numeric flag rules.

Release build, macOS ARM64, .NET SDK 11.0.100, runtime 11.0.0, Dapper 2.1.89, Microsoft.Data.Sqlite 11.0.0, SQLite 3.53.4. Six rounds rotating variant order, a fresh process per stage, one temporary database per variant per round. Backfill: 10,000 issues, 100,000 status changes, four statuses. Sync: update 100 issues and repeat 1,000 immutable changes. Derive: full raw read, calculation and replacement including 110,000 intervals and 10,000 first-commit rows. No network. Elapsed time and managed allocations exclude fixture setup, initialization and output verification. Peak RSS includes process startup and fixtures.

Agreed before measuring: relative to prepared, allow the larger of 10% or 100 ms extra median elapsed time, the larger of 25% or 10 MiB extra managed allocations, and at most 32 MiB extra peak process memory per workload. Figures below are median ms (range), median allocated MiB and maximum observed RSS MiB.

| Workload | Prepared | Selective | Broad |
| --- | --- | --- | --- |
| Backfill | 551 (541–566), 190, 193 | 588 (576–613), 220, 196 | 866 (831–896), 379, 199 |
| Incremental | 274 (271–291), 92, 176 | 277 (275–298), 93, 177 | 282 (281–299), 94, 177 |
| Derive | 797 (772–808), 354, 195 | 876 (858–895), 417, 195 | 1,228 (1,171–1,286), 673, 196 |

All passed peak memory. Broad failed time and allocations on backfill and derive. Selective passed the whole-workload limits, not necessarily each isolated batch. The 19-field insert rose from 43 to 125 ms and from 26 to 89 MiB allocated. This buys explicit field associations, not speed. Keep that conversion conditional on measured headroom at representative scale; retain the helper if the benefit or limits do not hold. Small status batches took under 1 ms in every measured variant.

Prepared sync spent about 196 ms reading raw data and 62 ms serializing and hashing it, about 94% of this local operation, not of an end-to-end connected sync. [Can incremental collection avoid rereading and hashing the entire raw store safely?](29-raw-digest-cost.md) owns that separate comparison.

### Verification and limits

Separate verification runs compared table scans, raw digests, five ordered view results and both Markdown checksums across variants. Checks covered UTC millisecond text, nullable values, numeric flags, updates and duplicate changes. Cancellation during raw replacement and midway through wide-row writes preserved earlier data. A separate mixed-value fixture checked populated and absent timestamps and flags outside timing. These checks passed for the exercised cases, not every host or batch.

Before adoption repeat on the published standard-user Windows build with representative volumes and actual proposed batch selection. Recheck after provider, native distribution, schema or mapping changes, including D173. Require the same workload limits, transaction and cancellation behavior, independently inspected stored values, digest, views and report parity. No real store, production change or new dependency was used.

## Follow-up

The owner broadened the review on 2026-12-12. D183 remains evidence about the measured write patterns, not a verdict on all Dapper uses. Compare [named prepared binding and generation](37-prepared-binding.md) and [Dapper read mapping and type handling](38-dapper-read-mapping.md) before final package selection. Consider whether the design prevents mapping mistakes and separates persistence from domain rules, not only whether it runs faster.
