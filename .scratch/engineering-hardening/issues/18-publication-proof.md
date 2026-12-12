# What must Telltale prove about a previously published sprint?

Type: grilling
Status: resolved
Blocked by: 09

## Question

Within the [retention rules](09-retention.md), if a later backfill changes last quarter's report, must we show what leadership saw, explain why it changed, or reproduce the original calculation? These are distinct promises. Today's run row is replaced at derive; report files are overwritten. A digest identifies inputs but cannot reconstruct them. A rerun may not recover earlier host observations.

Compare retaining current outputs only, a deliberate publication event freezing the report and summary with aggregate facts and provenance, and retaining sufficient approved inputs for actual replay. Price privacy, access, integrity, retention, supersession and restoration. Consider as-of time, raw digest, effective non-secret settings or their fingerprints, baseline, coverage, rules/build versions and artifact checksums. Review each field by audience: the full config, repository list or raw facts do not belong in a leadership archive. A checksum alone is not proof against deliberate replacement.

Decide minimum assurance, what happens on partial collection or interrupted publication, and how a later correction is identified. Demonstrate with two synthetic runs of the same sprint separated by a backfill. A file-level archive may be independent of a new renderer or freshness manifest; state if either is genuinely required. No remote publishing.

## Answer

**Owner decision D182, 2026-12-12.** Preserve deliberate publication versions, not every `run` or `report`. Freeze the reviewed Markdown pair privately before manual sharing. Record the operator's confirmation separately for each file. This establishes what was prepared and what the operator says was shared, not receipt, the cause of every change or exact replay.

### Evidence and scope

[ReportFiles](../../../src/Telltale.Reporting/ReportFiles.cs) replaces working files in sequence. A report can be newer than its summary. [DerivedSource](../../../src/Telltale.Core/Storage/DerivedData.cs) describes the current rebuild and includes repository scope. Copying today's settings beside yesterday's files would not establish their provenance. Neither a digest nor a new backfill reconstructs lost source observations. Keeping only current files loses the published version; retaining historical inputs for replay would reopen [D174](09-retention.md#answer). The owner chose exact documents and a small private record instead.

### Prepare, share and correct

1. Leave ordinary generation and Markdown unchanged. On explicit preparation, verify both reviewed files and the private provenance belong to one successful generation. Bind their exact bytes to generation-time evidence, not filenames, timestamps or whichever derive is current. Refuse a mixed, edited or unverifiable pair; regenerate and review rather than substitute new results. This file-level work needs that binding, not D181's new renderer or a general freshness manifest.
2. Stage both files and the manifest under the D172 workspace lock. Expose only a complete, verified version as prepared. Never overwrite an existing version. Interrupted staging is not a publication; reconcile or clean it up safely. An interrupted confirmation leaves any unconfirmed file unconfirmed. Never infer sharing from preparation, a command exit or a write.
3. Review each file for its audience. An unaffected summary may be shared after a host failure. Share partial figures only when the shared document itself explains the limitation. Share the reviewed copies manually through approved channels, never the workspace or manifest. Confirm report, summary or both without recording recipients. Preserve the frozen files and generation facts when recording confirmation.
4. A correction is a new version. Record the earlier file it supersedes and a short reason supported by evidence, or unknown. Supersede only on confirmation of that corrected file. A summary-only correction leaves the last shared report current. Preserve prior versions subject to retention and any required withdrawal.

### Private evidence and limits

Keep sprint and version references, generation and data-as-of times, preparation and confirmation times, raw digest, effective non-secret settings fingerprints, baseline selection, coverage, rules and build versions, checksums of both files, per-file sharing and correction history. No recipient identity, secrets, full configuration, repository lists, raw records or second aggregate export. Only the audience-appropriate Markdown leaves the archive. Use the existing private workspace and D174 review, disposal and restore checks. Verify checksums before use and after restore. Reject incomplete or mismatched evidence; never silently restore a retired version or infer a missing confirmation. Local checksums detect accidental changes, not deliberate replacement of both files and manifest. Laptop loss may destroy the record.

### Synthetic example and delivery checks

- Run A: freeze a sprint with summary cycle median **4.0 days** as v1 and confirm both files. Backfill and run B: the working median becomes **4.5 days**. The raw digest differs; baseline, settings fingerprints, coverage and build match. v1 must still show 4.0. This identifies changed inputs, not which issue caused the difference.
- Freeze v2 and confirm only its summary as a correction to v1's summary. The last shared pair is now the v1 report and v2 summary, not both v2 files. Verify the original bytes, private manifest and independent confirmation history. Also test a partial host read, a mixed pair after a failed summary replacement, intervening derive, interruption at each stage, duplicate version, altered bytes, restore after disposal and forbidden markers in both documents and diagnostics.
- Defer automated comparisons until manual inspection is inadequate, signing until independent tamper evidence is required, and replay unless an audit requirement justifies revisiting retention. Remote publishing remains out of scope. This was a planning example, not an executed backfill or publication.
