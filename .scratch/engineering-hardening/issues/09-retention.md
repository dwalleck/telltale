# What must survive a backfill, and what must expire?

Type: grilling
Status: resolved
Blocked by: 03, 08

## Question

Given [organizational controls](03-managed-device-constraints.md) and the [approved facts and labels](08-data-minimization.md#answer), what lifecycle is justified for each fact and artifact? Balance the pilot and pooled baseline, audit needs, historical evidence that cannot be re-observed, and the cost of keeping work identifiers. Do not invent retention periods or treat legal or organizational policy as a code default.

Apply [Where may operational files live and who may read them?](06-workspace.md#answer) (D172) to private working copies, operator and scheduler captures, and separately shared report copies. Cover Jira history, review classifications and observed closures, issue keys, commit links and SHAs, derived rows, logs, configuration backups, temporary files, reports, publication records and database backups. D123 and D128 currently distinguish enabling evidence from switching it off: disablement does not purge everything immediately. Would earlier erasure require an explicit change to D128? `secure_delete` and a targeted VACUUM are not backup expiry.

For D173, distinguish the in-place removal of retired hashes and status categories from physical cleanup and expiry of older copies. Include pending GitHub reviews never retried after a repository leaves scope, and previously copied labels if the board naming rule fails. Do not treat zero remaining hashes as permission to discard the salt.

What evidence should survive interruption between committing a cleanup migration and completing its separate VACUUM? The [current store review](../research/encryption-options.md) found that the migration ledger can record success while the in-memory rebuild request is lost. Decide whether cleanup must resume, be reported as outstanding or be handled by a separate operational control.

Identify responsibility, trigger, authoritative copy, deletion evidence and restore behavior for each class. An expired record must not be silently restored or converted into zero observations. If required history is no longer available, define the refusal or coverage constraint rather than altering any metric. The publication decision must fit these limits; future session summaries cannot be assumed refetchable (ADR-0002).

## Answer

**Owner decision D174, 2026-12-11.** The operator manages retention by purpose, with a review at pilot close. No separate Telltale approval process, fixed retention period, automatic age-based purge or permission to reset a store. Applicable organizational rules still govern; [managed-device constraints](03-managed-device-constraints.md#answer) established no policy guarantees. Revisit this decision if an obligation cannot be met manually. Block the affected use rather than assume authority to keep, copy or erase data.

### Evidence and limits

[SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) replaces Jira issues, changes and sprints transactionally, retaining status names for history and keeping PR rows separately. With evidence off, a backfill also clears PR evidence across hosts. A fresh fetch cannot guarantee past scope, link state, first-observed classifications or earlier closures. A pooled baseline cannot be reconstructed from sprint medians. [ADR-0002](../../../reference/adr/0002-local-sqlite-with-rebuildable-derived-layer.md) makes derived data rebuildable, not every input; do not assume future session summaries can be fetched again.

`InitializeAsync` commits migration history before a separate `VACUUM`. Its rebuild flag lives only in memory. Interruption can therefore leave an applied migration with no retry. `secure_delete` on current writes does not address earlier free pages or other copies. These are findings from code, not evidence of an incident.

### Who keeps what, and until when

Use [the enrolled private workspace](06-workspace.md#answer) and D169 diagnostics throughout. At pilot close the operator reviews each class separately, retains only what still serves comparison, audit or recovery, and retires it when that purpose ends, subject to applicable obligations. Do not wait for pilot close to handle a known violation or required deletion.

| Authoritative source or copy | Action and trigger |
| --- | --- |
| Jira for current facts; live store for accepted history | Refresh without a snapshot archive. Check required pilot and pooled baseline coverage before replacement. Stop before losing required history. A changed source may prevent exact replay; do not promise it. Keep status labels needed by retained history only under D116. |
| Live PR observations | Preserve permitted first-seen classifications and observed closures across backfills. On confirmed repository removal, end pending retries and clear even unreachable GitHub author hashes. A failed list or missing roster is not removal. On return, recover the author if needed; failed recovery stays unread, not no review. Preserve the original salt and fingerprint even at zero hashes (D171–D173). |
| First-commit evidence in the live store | Keep D123 and D128 rather than purge on a settings change. Stop use immediately when disabled. Issue keys, links, PR key rows, SHAs and commit times expire on corresponding rewrites or an off-state backfill, including inactive hosts on that backfill. A separate required erasure cannot rely on a future rewrite. Check coverage before backfill; refuse affected use if safe removal cannot be established. |
| Derived rows and views | Invalidate affected results on removal or replacement. Rebuild only from permitted facts. Where required inputs are gone, refuse the affected result unless its existing contract explicitly represents missing coverage. Never substitute zero, silently shrink a baseline or change eligibility. |
| Staging files, SQLite journals and sidecars | Telltale removes its own safe temporary files at completion or after verified recovery under the workspace lock. Confirm removal or report outstanding cleanup. Never delete active or uncertain recovery material as litter. |
| Diagnostics, operator and scheduler captures | No authoritative history here. Operator checks private captures and removes them when troubleshooting ends. Record any externally managed copy still outstanding. |
| Active configuration, dated configuration copies and database backups | Only the enrolled live configuration and store govern ordinary use. Operator retires private copies when rollback or recovery need ends, including legacy copies containing retired fields. Do not promote a backup automatically or use it as a historical archive. |
| Working report and summary, shared copies and publication records | Working files are replaceable, not proof of what was shared. Operator reviews them separately from deliberately shared copies, tracks withdrawal or correction with recipients through approved channels and retires publication evidence when its audit purpose ends. [What must Telltale prove about a previously published sprint?](18-publication-proof.md) decides the proof within these limits, not a right to archive raw facts. |

If a board label violates the no-names rule, stop affected use and sharing, correct the source and check obsolete labels, derived rows, reports, captures, shared copies and backups before resuming. A sync is not proof of correction. Track unresolved copies without repeating the label.

### Cleanup, evidence and recovery

- Record cleanup due durably **in the same transaction** as the relevant migration, including D173 removal. Cover older stores where the earlier rebuild cannot be proven. Block normal store use, including offline reads, until a writable initialization under lock completes `VACUUM` and records success. Retry after interruption, including after a rebuild but before acknowledgement. Report failure safely; a migration ledger entry alone is insufficient. This proves a live-file rebuild, not media sanitization or backup expiry.
- The operator keeps a private disposal record separate from database backups: date, non-identifying scope, action, confirmed outcome and outstanding copies. Check actual remaining rows or files and record separate confirmation for shared or managed copies. Do not log names, work identifiers, paths or deleted content. Keep this record available while it is needed to check recovery or audit.
- Before [cutover or restore](11-cutover.md), reconcile the candidate against that independent record. Reapply exclusions, required removals, migrations and cleanup before activation. Verify salt continuity, coverage and rebuilt results. Do not revive expired facts through restore or refetch. If the record is unavailable, too coarse to establish safety or conflicts with the candidate, refuse an uncertain restore rather than guessing. Shared copies are not recovery sources.

### Independent verification before delivery

Use synthetic fixtures as a standard user. Compare reopened tables and expected pooled figures before and after refresh, including a missing baseline sprint, changed links, first-seen classifications and reopened PRs. Contrast repository removal with outages and failed re-addition. Check disablement, partial rewrites and an off-state backfill across inactive hosts. Interrupt migration before commit, after commit and after rebuild; simulate insufficient space, verify blocked reads and successful retry, and inspect the live file separately from an unchanged old backup. Exercise safe staging cleanup versus active journals, a copied unsafe label, missing disposal evidence and a pre-D173 restore. Check both streams, files and refusal outcomes independently. No live data, deletion, migration or tests were used in this planning decision.
