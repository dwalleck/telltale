# Can DbUp simplify migrations while preserving the existing journal and cleanup guarantees?

Type: prototype
Blocked by: 09, 12, 20

## Question

Compare the embedded migration runner in [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) with DbUp and its SQLite support under [D184](20-storage-interfaces.md#answer). Model a new store, an existing `schema_migration` journal and a partially upgraded synthetic store. Use versioned primary sources; distinguish documented behavior from assumptions. No package installation, production migration or live store.

Trace embedded resource naming and order, previously applied scripts, transaction ownership, failure between script and journal writes, locking, cancellation, restart and rollback. Show how [D174](09-retention.md#answer) records cleanup due in the migration transaction, runs VACUUM outside it and blocks normal use until completion. Include [protected recovery](11-cutover.md#answer) and a pre-D173 store. Which custom journal, adapter or cleanup code remains? Do not trade migration compatibility for a shorter runner.

Identify the real provider-backed rehearsal required before adoption, package and native dependencies, measurable maintenance benefit, failure modes and a route back under [D177](12-dependency-policy.md#answer). Recommend conditional adoption, retaining the runner or deferral with a trigger.
