# How should a collector return usable work when a read stops?

Type: prototype
Status: resolved
Blocked by: None

## Question

Would explicit results simplify the pipeline without conflating collection failure with measurement coverage? Compare the existing exceptions carrying batches with a small union or record hierarchy for completed, interrupted-with-usable-work and failed reads. Start with a throwaway state table reviewed with the owner, not an application rewrite.

Trace Jira failure, independent development-link kinds (D140/D145), retained links for unchanged issues, refusal of one PR vs the client giving up, host replacement, failure of one of two hosts, cancellation, persistence failure and simultaneous report failure. For each, show committed facts, host/source state, whether later sources run, what `run` vs `sync` writes, notices and exit status. A report can be written and the command still fail. Do not treat a failed store write as a recoverable host outcome.

Include [Who authorizes a credential destination?](02-destination-trust.md#answer) (D170): distinguish preflight refusal from approval lost between pages and from loss of workspace enrollment. Show which independent reads may continue and which effects can still be confirmed. Include [How should secrets be provisioned, rotated and recovered?](05-secret-lifecycle.md#answer) (D171): skip an unverified secondary operation without simulating a request refusal, and distinguish token expiry during paging from an item refusal.

Compare against `PipelineSteps`, `PullRequestCollection`, the broad-catch and truthful-message review cases, and the synthetic pipeline harness. Identify what should remain exceptional and ask the owner which interface, if any, earns the migration. Do not redesign retry mechanics or change eligibility rules.

## Answer

**Owner decision D178, 2026-12-12.** Adopt a small C# 15 union for expected collector outcomes. Keep collection, persistence and measurement coverage separate. Change one behavior: a backfill replacing a host source must finish that source read before replacing its history. The owner approved the state table and the [throwaway interactive prototype](../prototypes/collection-outcomes.html) (local branch `prototype/collection-outcomes`, commit `0f23004`, same path; not for production).

### Why change the interface?

[PipelineSteps](../../../src/Telltale.Pipeline/PipelineSteps.cs) catches failures carrying development-link work and combines failures across collection and reporting. [PullRequestCollection](../../../src/Telltale.Collectors/PullRequests/PullRequestCollection.cs) catches a stopped read, writes its batch and continues. Its write sets `ReplacesHost` even for a stopped replacement. Today that can remove the earlier source's events and closures before the new read finishes. Keeping these exceptions costs less migration work, but callers must know which exceptions carry work and when to persist it. Independent status flags allow contradictory combinations.

Use `Completed(batch)`, `Interrupted(usableBatch, failure)` or `Failed(failure)` at the collector seam. These describe a read, never a commit. A completed batch may contain refused items. A failure without a batch may still require a failed-source record. Carry safe reasons, not raw exception messages. A secondary operation skipped before sending is explicitly not attempted, not a fabricated item refusal. The pipeline owns persistence, continuation and confirmed-effect notices. Keep cancellation, storage failures and unexpected defects exceptional. Do not introduce a general result framework, change retry budgets or infer measurement eligibility from the union.

### Approved state table

Unless stopped below, continue independent approved reads. `sync` writes collection facts and states only. `run` additionally derives and writes the report and summary when existing guards permit; file success does not clear a collection failure. A backfill does not derive or report. Preserve earlier confirmed commits, including Jira's batch when a later host fails.

| Event | Store and continuation | Operator outcome |
| --- | --- | --- |
| Required destination missing at preflight | No credential reads, sends or store mutation. Stop. | Refused before collection; exit 1. |
| Core Jira fails, including lost approval during paging | No new Jira batch or watermark. Stop before links, hosts or reporting. | Identify the failed stage; exit 1. |
| One link kind fails | Save usable answers and per-kind state. Continue the other kind and hosts where authorized. Preserve D140/D145 and D153/D157 counting: one or two unanswered items can finish; three or more asked with none answered fail that kind. Keep the separate consecutive-failure rule. | Identify the kind and retry need. Failed source: exit 1 even after reporting. |
| Link refused or client stops at an issue | Keep prior evidence only for an unchanged issue; remove stale evidence for a changed issue. Retry either way (D154/D156). | Say what was kept only after confirmation. A retained current answer need not reduce coverage. |
| Single PR refused vs client gives up | Item refusal records item state and continues under existing thresholds. A give-up leaves the loop. Save only usable work, including permitted failed item states, and mark that host failed. Without usable work retain prior facts and record failure. Continue the second host. | Item refusal alone may exit 0. Host failure exits 1, even with a report. Never call an unread host empty. |
| Source changes | Refuse `sync` and `run` before Jira. On backfill, replace source and history together only on `Completed`, not on `Interrupted` or `Failed`. Keep the previous source and history on failure; do not mix sources. Continue independent hosts. | Report removal only after commit. Otherwise say replacement was not activated and another backfill is needed; exit 1. Repeated throttling may lose replacement progress. Revisit staging if this prevents completion. |
| Secondary access unverified | Skip that operation without sending or counting an item failure. Record incomplete coverage without advancing completion. Keep independent evidence. | Name what was not read; exit 1. |
| Service approval lost or token expires between pages | No next send with that grant. Stop affected reads; apply the Jira or host rule above. Only still-authorized independent work can continue. | Distinguish local refusal from expiry and remote rejection; exit 1. |
| Workspace lost, write fails or cancellation | Stop. No later reads or reporting. No access through an untrusted workspace. Do not turn a write failure into a failed host or claim an uncertain commit. | Confirm only known effects. Exit 1 for lost trust or write failure, 130 for cancellation. |
| Host and output both fail | Keep all confirmed effects. A failed derive prevents report generation; a failed summary replacement may leave the report replaced. | Give both failures and each confirmed file outcome; exit 1. |

### Verification before rollout

Use the [synthetic pipeline harness](../../../tests/Telltale.Pipeline.Tests/Harness/PipelineHarness.cs), recording handlers, injected write failures and independent inspection of reopened rows, source identity, historical closures, watermarks, both streams, files and exit codes. Follow the [review rules](../../../reference/CODING_STANDARDS.md): prove no next send after a client give-up, distinguish local skips from requests, and never announce persistence before commit. Compare equivalent `sync` and `run` inputs, simultaneous failures, partial replacement followed by a successful retry, and unchanged-source partial progress. Demonstrate the interrupted replacement case fails against current behavior. The prototype exercised synthetic decision paths only; no production implementation or .NET verification occurred.
