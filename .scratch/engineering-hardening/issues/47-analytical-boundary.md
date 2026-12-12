# Should operational and analytical data have physically separate boundaries?

Type: grilling
Blocked by: 10, 20, 44

## Question

Revisit D184 and ADR-0002 on access isolation, independently of the cost of copying views. Compare one guarded store with narrow interfaces, an isolated aggregate projection for a single generation and a separately published aggregate-only SQLite database. For each, show what the renderer, owner SQL, a future pseudonymous reader and another process under the same Windows account could actually access. What would enforce a boundary beyond a different filename?

Trace a rebuild interrupted during publication, stale or mismatched generations, revoked access and restore after disposal. Address schema validation, authorization including attachment attempts, protected temporary files, duplication, atomicity and recovery. A separate file is not permission to distribute it. Preserve D48, existing query results and refusals, freshness and leadership exclusions.

Use materialization measurements if available, not as a prerequisite for considering privacy. Give independent synthetic isolation and parity checks, the migration and rollback cost, and a trigger if deferred. Name any ADR or owner decision that would need amendment.
