# Where may operational files live and who may read them?

Type: grilling
Status: resolved
Blocked by: 03

## Question

Under the [managed-device constraints](03-managed-device-constraints.md), which workspace policy protects manual and scheduled runs without silently starting a second store? `AppServices.ForProduction` resolves configuration, data and reports relative to the current directory. Root-only ignore rules do not enforce access or prevent synchronization. `discover` can keep dated backups and report replacement creates adjacent temporary files.

[Who authorizes a credential destination?](02-destination-trust.md#answer) fixes one active enrolled root per deployment for network use (D170). How will directory identity be verified across moves, replacement at the same path, aliases and scheduled starts? Distinguish failure to verify the workspace from a missing network grant on an offline command.

Compare a managed per-user non-synced location such as LocalAppData, an explicitly provisioned directory and an approved legacy location. Decide ownership and access checks, shared or redirected directories, inherited permissions, behavior when permissions cannot be verified, explicit export and treatment of temporary files, journals, backups and captured output. Keep laptop-specific policy in the host. Distinguish offline disk protection from access while signed in.

Specify what the operator sees from a different working directory, with a scheduled identity, conflicting stores or a locked report. Identify a synthetic Windows permissions check, a portable path-selection check and what needs a separate cutover decision. Do not silently relocate data.

## Answer

**Owner decision D172, 2026-12-11.** Manual, scheduled and offline commands use one explicitly enrolled private workspace per deployment. The launch folder never chooses a store. No elevation, automatic relocation, permission repair or implicit recovery.

### Evidence from the tree

- [AppServices](../../../src/Telltale.Cli/AppServices.cs) supplies relative configuration, database and report paths. The [README](../../../README.md#where-files-go) tells users to work outside the clone; [ignore rules](../../../.gitignore) neither control file access nor prevent synchronization. [QueryCommand](../../../src/Telltale.Cli/Commands/QueryCommand.cs) reads the supplied SQL file directly.
- [PipelineSession](../../../src/Telltale.Cli/Commands/PipelineSession.cs) permits a missing database for collecting commands. [StoreLock](../../../src/Telltale.Cli/StoreLock.cs) creates the parent and locks beside the database, and [SqliteStore](../../../src/Telltale.Storage.Sqlite/SqliteStore.cs) can create the file. Even offline store commands initialize SQLite. [DiscoverCommand](../../../src/Telltale.Cli/Commands/DiscoverCommand.cs) replaces configuration separately via an adjacent temporary file and can keep dated copies. [ReportFiles](../../../src/Telltale.Reporting/ReportFiles.cs) stages both files together but replaces the report first.
- [Which protections does the managed Windows environment actually provide?](03-managed-device-constraints.md#answer) establishes no policy guarantee. [SQLite encryption evidence](../research/encryption-options.md) distinguishes offline disk protection from access while signed in and identifies possible temporary files outside the database directory.

### Enrollment and access

- Suggest a dedicated folder under the user's LocalAppData at setup. Accept an explicitly chosen local folder, including an existing work folder in place, only under the same checks. A fixed default alone cannot establish privacy and would force unnecessary moves. Do not scan for stores, adopt a nearby copy or silently switch roots.
- Require an operator-owned, non-synced location outside source checkouts. Refuse shared, network or redirected locations, detected sync roots, junctions, symbolic links and unsafe aliases. Where synchronization cannot be established programmatically, require operator confirmation **based on approved guidance** at enrollment and after relevant changes. Neither a folder name nor a click overrides detected risks or unresolved uncertainty.
- Check effective access, including inherited rights, parents that permit replacement, child directories and existing files. Only the enrolled user, necessary OS access and approved management access are permitted. Safe inheritance is acceptable. Refuse other ordinary users' read, modification or substitution rights and unverifiable ownership or permissions. Protect new files from creation; do not silently change existing permissions. These checks do not defeat privileged access, code running as the operator or offline disk access.
- Keep the protected enrollment outside copied files (D170–D171). Bind the Windows user, laptop and deployment to both the canonical path and volume/directory identity. Validate the actual objects on use, not just a path string at setup. Reject substitution between validation and use, including an unsafe child or linked file. Moving, copying or replacing the root, even at the old path, requires explicit enrollment; activating a new root retires the old one. Keep Windows checks in the host; pass verified locations to the existing pipeline and storage interfaces.

### What commands do

| Situation | Operator-visible behavior |
| --- | --- |
| Different launch folder, including a scheduler's default directory | Use only the enrolled root. Ignore configuration and stores in the launch folder. Keep `config/`, `data/` and `reports/` relative to the enrolled root, including D164's report pair. `query --file` also resolves there; accept only a verified file inside the root. Refuse escapes and aliases. Inline SQL and the D48 metric-view guard are unchanged. |
| Wrong scheduled identity, missing or ambiguous enrollment, failed access check | Refuse before using operational data, creating files, reading network secrets or sending requests. Give a safe reason and enrollment or recovery step, exit 1, no prompt or fallback. If verification is lost mid-run, stop further access through untrusted paths and further sends; report confirmed effects. Offline commands need verified workspace access but no network grant. Preserve D171's absent-salt versus vault-failure distinction. |
| Explicitly new enrollment | Setup and discovery can prepare the workspace without creating a database. Only an explicit first `backfill` may create it after preflight. `sync` and `run` direct the operator to that step. A confirmed initial Jira commit stands even if a later host fails. |
| Existing verified store without a watermark | [D27](../../jira-flow-report/issues/09-separate-commands-and-incremental-sync.md) still starts `sync` at `backfillStart`. An absent database is not this case. |
| Established store missing, replaced, unreadable, conflicting live candidates or uncertain interrupted creation | Refuse ordinary use, including a creating `backfill`, until explicit recovery establishes the authoritative store. Never pick the newest copy, promote a backup, infer an empty store or use `--allow-empty` to bypass this. Track initialization and expected live-store identity independently of mere file existence. |
| Concurrent commands or locked report | One exclusive workspace lock covers discovery and every store command, including offline initialization. Fail promptly on contention; distinguish it from access errors. No alternate location or retry loop. If a report or summary is locked at precheck, leave the existing pair intact. If replacement fails later, identify each confirmed result, e.g. report written but summary not replaced. Advise releasing the lock and rerunning `report`, not repeating collection. |

Use [What may a failed command disclose?](01-safe-diagnostics.md#answer) for both streams: fixed labels, not resolved paths or identities. The location change requires updates to setup instructions, scripts using relative or external SQL files, scheduler guidance and recovery runbooks.

### Other copies and audiences

Keep configuration and dated backups, the live store, journals and sidecars, locks, application temporary files, local working backups, reports, summaries and any Telltale-managed captures under the same protection inside the workspace. No alternate scratch folder on failure. SQLite TEMP or sort spills outside the root require independent evidence of equivalent privacy or must be prevented. Do not assume database encryption covers them. Operator or scheduler captures must use equally private destinations; the CLI cannot control shell redirection or a scheduler's logs.

Working reports remain private. The operator may deliberately share reviewed, audience-appropriate copies through approved organizational channels only, never the workspace. No export command or automatic publishing for the pilot. Revisit export only if an approved distribution requirement makes manual sharing insufficient.

### Independent verification and delivery gates

- **Portable synthetic checks:** inject enrollment and filesystem decisions. Launch from unrelated directories with decoy configuration and databases. Verify the selected paths and unchanged decoys, SQL containment, no writes or sends on refusal, new versus missing versus verified empty stores, interrupted first creation, confirmed Jira commit followed by failure, lock contention and both report replacement failure points. Inspect the files and both streams, not just exit codes.
- **Standard-user Windows checks before relying on these protections:** use disposable fixtures to compare safe inheritance, broad read or parent replacement rights, unverifiable access, path aliases, moves and replacement at the same path. Verify created files' permissions, actual lock behavior and SQLite scratch placement under load. Use approved fixtures or synthetic denials where the user cannot construct a case; do not request elevation or count a fake as Windows proof. Check the enrolled identity and different starting folder separately before enabling scheduling. Manual operation must not depend on it.
- **Gates, not assumed approvals:** confirm storage, sync exclusion and permitted access before rollout. If the checks cannot be met as a standard user, block that location. [Which upgrade or planned reset can the operator safely perform?](11-cutover.md) owns enrollment of existing stores, interrupted handoff, restoration and retirement, not this decision. [What must survive a backfill, and what must expire?](09-retention.md) owns lifetime and erasure; [Does the laptop need database encryption in addition to managed controls?](10-at-rest-protection.md) owns offline protection and spill evidence. No live verification, file move or permission change occurred.
