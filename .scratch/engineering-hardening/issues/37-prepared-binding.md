# Can named or generated parameter binding preserve prepared-command performance?

Type: prototype
Blocked by: 12, 19, 20

## Question

The first store used named Dapper writes (`1dc10f7`). Prepared commands followed for derived rows (`1b64f52`) and raw batches (`3471b9b`). [D183](19-sqlite-comparison.md#answer) measured sequential Dapper projections, not every way to bind named fields. Can we remove the need to synchronize SQL placeholders, a parallel list of parameter names and positional arrays while retaining one prepared command and reusing its parameters?

Compare the current helper and standard Dapper with cached named binding, an explicit typed binder and generated binding. Investigate Dapper.AOT as a separate build-time candidate, not a requirement for native AOT deployment. Check versioned primary sources for actual SQLite support, interceptable call shapes, diagnostics, command and parameter reuse and fallback behavior. Distinguish generated mapping from preparation and from merely caching a command. No installation or production changes during planning.

Use the synthetic changelog and 19-field first-commit cases from `prototype/dapper-writes` at `7b3a43e`. Show the edits needed to add or rename a field, swap two compatible values, omit a binding and alternate null and present values across rows. What fails at compilation, binding, execution or only in a behavior check? Show where SQL, conversions and invariants live, what a reviewer still has to keep in sync and what additional machinery must be maintained.

Preserve [storage responsibilities](20-storage-interfaces.md#answer), transaction ownership, cancellation, rollback, UTC millisecond text, numeric flags, ordering, digest equality, view answers and report bytes. Separate binding from full-store reread and digest costs. Reuse D183's workload, variation and time/allocation/peak-memory limits as the comparison baseline. Record absolute costs as well as maintainability and correctness benefits. If a design warrants revisiting a limit, put that trade-off to the owner explicitly rather than silently changing it.

State which batches, if any, benefit and how to revert. Distinguish measured results from modeled candidates. Require executable parity and published Windows checks plus [D177](12-dependency-policy.md#answer) before adoption. Coordinate with [read-side mapping](38-dapper-read-mapping.md) without assuming the same solution fits reads and writes.
