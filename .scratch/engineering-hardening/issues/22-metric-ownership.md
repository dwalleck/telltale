# What should a metric own without duplicating shared facts?

Type: grilling
Status: resolved
Blocked by: 16, 20, 21

## Question

Use a real example such as first-commit evidence or time in status to compare today's layered ownership with a capability-oriented module inside the existing application. The code map shows how one change can cross host reads, configuration, raw facts, derived schema, SQL views, coverage, reports and tests. Which of those changes are essential and which are accidental coordination?

With [coverage semantics](16-measurement-coverage.md), [storage interfaces](20-storage-interfaces.md) and [freshness checks](21-freshness.md) established, sketch the smallest interface for one metric's derivation rules, recorded inputs, derived schema, metric views, typed result and tests. Keep shared source semantics, hashing at import, intervals, business days, sprint rules, rank calculations and atomic rebuild shared. Do not turn differing issue and PR overlap rules into one. Respect SQL embedding, assembly fingerprints and existing query names. Compare moving ownership only when a metric changes with moving a whole project at once.

Trace D171's unverified Jira link and Azure thread operations through storage, derivation and D180's reporting interface. Where should the reason for a skipped read live so that it cannot be mistaken for an empty response, a refusal or an Ops failure? Preserve independently observed evidence and existing public query contracts.

Show a proposed change before and after in terms of knowledge required, independent verification and risk. Name one incremental seam or justify leaving ownership alone. A separate assembly per metric, generic repository, mediator, broker, event sourcing or new process must justify real variation; the review favored deferral, not a blanket ban.

## Answer

**Owner decision D186, 2026-12-12.** Group each metric's responsibilities within the existing projects when that metric next needs substantive work. Start with first-commit evidence. Track unresolved secondary reads separately from the facts already held, and expose their reasons through an aggregate-only companion metric view. No change to existing query contracts, eligibility rules or baselines.

### First change and ownership

Today [Derivation](../../../src/Telltale.Core/Derive/Derivation.cs) calls [FirstCommitEvidence](../../../src/Telltale.Core/Derive/FirstCommitEvidence.cs) separately for attribution and sources, chooses empty results when disabled and assembles several lists. A change to link coverage requires the coordinator to know which calculations share inputs. Retaining this split avoids moving code but leaves those choices spread across callers.

Instead, give first-commit evidence one calculation entry point. Pass delivered issues with their existing work-entry times, the relevant shared facts from the coherent snapshot, and effective evidence settings including exclusions, repositories and link scope. Return one typed result containing issue and PR facts, attribution routes, candidates and source coverage, including the disabled case. The coordinator supplies inputs and includes the result in the atomic rebuild; it does not decide attribution, candidate status or coverage. A shared SHA remains a candidate, not proof of attribution.

- The metric owns rules, D185 input classification, its derived row shapes and SQL views, D180 typed interpretation and behavior checks. Group related files by convention across the current projects. SQL execution, ordering, embedding, compiled and SQL fingerprints and the single rebuild transaction stay shared. Keep existing public view names and columns. D181 renderers still own wording and formatting.
- Collection owns source semantics and hashing at import. Share timelines, intervals, business calendars, sprint windows and ranking. Preserve distinct issue and PR overlap rules. Do not recompute Jira delivery or work-entry facts inside first-commit evidence.
- Moving every metric at once would increase regression risk without proving the interface. Defer separate assemblies, generic repositories, mediators, brokers, event sourcing and new processes until a concrete need for independently varying behavior, deployment or coordination justifies their cost.

### Unverified secondary reads

[PR timing](../../../src/Telltale.Core/Derive/PullRequestTiming.cs) distinguishes reviews not read from known merges. [SprintReport](../../../src/Telltale.Reporting/SprintReport.cs) currently explains missing review reads in terms of Ops membership. That would misdescribe an Azure thread operation skipped under D171. A command notice alone also cannot explain the gap on an offline report.

1. Record a fixed safe reason for the affected source, operation and scope alongside its collection outcome, separately from prior evidence. A skip sends no request, consumes no item refusal and advances no completion marker. Persist changes atomically with the applicable batch under D178/D184. Include reason changes in freshness checks even if measured values are unchanged.
2. Keep Jira PR links and commit links independent. Preserve evidence still valid for the issue and scope. Explain the skipped refresh without downgrading a sprint solely because a valid answer was retained. Missing required facts affect only dependent coverage under existing sprint and candidate rules. A verified empty answer differs from never having read the source.
3. When skipped Azure threads leave required histories unread, keep the host-wide unavailability of review and approval waits. Preserve prior events, observed merges and independent host results. Explain the skipped operation, not an Ops failure. Keep combined coverage rules intact.
4. Derive an aggregate-only companion view for typed report readers and guarded owner SQL under D48. Expose only fixed source, operation, affected measure and reason codes at the relevant scope. No work or person identifiers, raw messages, credentials or payloads. Retain existing view contracts; the new explanation must not require raw access from reporting.
5. Keep only the current unresolved reason. A later failed attempt changes the explanation to that failure; unrelated success cannot clear it. Clear only when the affected scope is resolved or deliberately retired. No permanent attempt log.

### Independent verification

Use synthetic fixtures to compare enabled and disabled evidence, first-PR selection, candidate-only SHAs, per-kind link coverage, derived rows, view answers and Markdown before and after moving ownership. Preserve ordering, nulls, zero counts, pooled baselines and report/summary bytes except for explicitly approved new explanations. Check SQL resource discovery and version invalidation, and interrupt the rebuild to verify no mixed generation is visible.

Contrast skipped operations, verified empty answers, refusals, unavailable Ops membership, retained and changed issues, independent merges and recovery of only one scope. Verify no denied sends, correct nonzero command outcome, reason-only freshness invalidation, persistence after reopening, and agreement between guarded queries and offline reports. Check the companion view and both streams for forbidden markers. No production changes or tests ran for this planning decision.

## Follow-up: pre-pilot architecture review

The owner reopened D186's assumption that existing projects and migration only when a metric next changes should be the default. Compare [module boundaries](39-module-boundaries.md), [domain invariants](40-domain-invariants.md) and [application composition](41-application-composition.md). [Which architectural decisions and migrations must precede the pilot?](42-pre-pilot-architecture.md) must explicitly settle the target and timing. Preserve the original decision as history; the comparison does not itself change eligibility, evidence handling or any ADR.
