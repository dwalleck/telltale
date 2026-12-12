# Does the laptop need database encryption in addition to managed controls?

Type: grilling
Status: resolved
Blocked by: 03, 07

## Question

Given [documented device protections](03-managed-device-constraints.md) and [available providers](07-encryption-options.md), which scenarios must Telltale itself address? Compare verified disk encryption plus restricted storage against independent database encryption for copies and backups. Neither protects a fully authorized, compromised process. The current SQLite file is not application-encrypted and contains linkable facts even without names; the SQL guard only governs Telltale queries.

If encryption is justified, specify the provider acceptance bar, independent random key protected by Credential Manager or DPAPI, organizational recovery custody, refusal when protection is absent, and how to verify a backup without revealing a key. If not, record the accepted residual risk, compensating controls and revisit trigger. Evaluate the cost of native support and loss of access separately from salt rotation.

How will the choice cover TEMP tables and sort spills from read-only metric queries, as well as journals and backup files? [Where may operational files live and who may read them?](06-workspace.md#answer) (D172) requires independent evidence of equivalent privacy for SQLite scratch outside the enrolled workspace or prevention of such spills. A codec can protect page data without covering all workspace files. What evidence on the published Windows host rules out accidentally loading stock SQLite?

State whether a synthetic restore and compatibility prototype is needed before selection. Record any unresolved provider-specific decision as a new question; no linking to plaintext stores, changing keys or moving data here.

## Answer

**Owner decision D175, 2026-12-11.** Retain standard SQLite for the single-laptop pilot, conditional on verified disk encryption and [private workspace controls](06-workspace.md#answer). These are rollout gates, not established facts. [The device inventory](03-managed-device-constraints.md#answer) confirmed no policy guarantees. If a required protection cannot be verified as a standard user, block the affected use. Do not require elevation or silently fall back to a less protected location.

### Evidence and accepted risks

[SQLite encryption research](../research/encryption-options.md) found that the current store requests no application encryption. Disk encryption protects offline storage; workspace access restrictions limit other users while the disk is unlocked. Neither the query guard nor pseudonymization prevents someone with a copied database from reading linkable facts. The owner accepts that risk for this pilot. Neither option reliably protects against a compromised process running as the authorized operator.

A supported codec could protect a database copied without its key, but would add native packaging, compatibility and key recovery obligations without protecting every temporary file or report. The suggested free SQLCipher bundle is unmaintained. No provider selection, separate database key or codec prototype now. The hashing salt remains independently required under D171; it is not an encryption key.

### Copies and recovery

- Keep intentional database backups inside the verified workspace for local rollback only. The owner accepts that losing the laptop may destroy irreplaceable observations. A backfill is not equivalent recovery.
- Verify whether managed backup tools capture operational files and that they create no unprotected copies. Do not assume a workspace permission or disk encryption follows a copy. Unverified protection blocks reliance on that arrangement; no intentional off-device backup is authorized here.
- Apply [retention and restore rules](09-retention.md#answer) to every copy. [Cutover](11-cutover.md) must demonstrate local recovery without reviving retired facts or bypassing cleanup. Keep reports, captures, journals, sidecars and staging files under D172. Deliberately shared report copies remain distinct from database backups.

### Independent verification before rollout

Use the published Windows build as a standard user with synthetic fixtures. Verify offline encryption for the actual volumes and effective access for the workspace and newly created files. Establish the loaded native SQLite library and version against the intended stock distribution. Exercise writes, rollback, interrupted cleanup, `VACUUM`, backup and restore; check actual file locations and permissions and compare restored observations and coverage with independent expectations.

Exercise TEMP tables and large sorts through read-only metric queries as well as writes. Verify actual spill destinations, restricted access, offline encryption and equivalent privacy outside the workspace, including after interruption. A small run with no observed spill is not proof. If equivalent protection cannot be established, prevent external spills and prove prevention or refuse the affected operation.

Reopen database encryption if policy requires it, off-device backups become necessary, deployment moves beyond the laptop or the accepted threats change. Before relying on a codec, require a synthetic compatibility and recovery prototype with independent key custody, published native provider identification, wrong/missing-key failures and proof that stock SQLite cannot read the protected fixture. No provider decision is pending for this pilot. No live verification, package change or data movement occurred.
