# Engineering hardening — session handoff

This is a resume point, not a second tracker. Read [the map](map.md) for scope and workflow, [tracker conventions](../../docs/agents/issue-tracker.md) for claims and [the decision ledger](../../docs/decisions.md) for owner rulings. Check current ticket files before relying on this snapshot. No private transcript is needed.

## Resume here

At handoff the map has 49 tickets: 23 resolved, one claimed and 25 unclaimed. Decisions run through D187. In the same checkout, resume [Is a time-zone library worthwhile without changing a business day?](issues/24-calendar-parity.md) if still claimed. Read its handoff and [demo](prototypes/calendar-parity.html) before asking the owner about preserving current figures versus separately reviewing numerical corrections. The model is not NodaTime. The probe is preserved on `prototype/calendar-parity` at `8b8400c`. Do not restart the demonstration unless needed.

If that claim has since been resolved, follow the map's frontier rules. Work one owner decision per session, get explicit agreement and update the answer, status, map and ledger together. Do not silently supersede earlier rulings. Decide the target architecture before the pilot and final package selection. Finish the whole map before drafting several focused specs, not one omnibus spec.

## Optional parallel research — proposed, not yet authorized

At handoff no unresolved ticket has `Type: research`. No new research tickets have been created and no agents have been launched. Ask whether the owner wants the proposed research split and which batch to launch unless the new request explicitly says. Without authorization, continue the owner discussion directly. Check for existing results and active runs before assigning anything.

Candidate batches (links point to the **existing interactive questions**, not research assignments):

1. [Temporal domain and rule versions](issues/36-temporal-domain.md), [prepared parameter binding](issues/37-prepared-binding.md), [Dapper read mapping](issues/38-dapper-read-mapping.md), [CsWin32 bindings](issues/26-credential-bindings-comparison.md).
2. [Link parsing](issues/27-link-parser-comparison.md), [Polly.Core](issues/28-polly-comparison.md), [DbUp](issues/31-dbup-comparison.md), [Verify.TUnit](issues/33-verify-comparison.md).
3. [Markdig](issues/34-markdig-comparison.md), [MockHttp](issues/35-mockhttp-comparison.md), [module boundaries](issues/39-module-boundaries.md), [domain invariants](issues/40-domain-invariants.md).
4. [Application composition](issues/41-application-composition.md).

If approved, separate factual questions from the interactive choices. Create and claim only authorized research work under the tracker rules. Link each question to its consumer and block only on essential evidence. Use the research and pi-subagents skills. Assign distinct output files under `research/` and keep shared tracker edits with the parent. Record launched work and where to retrieve findings so later sessions do not duplicate it. Recheck dependencies and links after edits.

Each researcher should inspect the relevant code and existing evidence, cite versioned primary sources, distinguish documentation from executed trials, and identify trade-offs, migration costs, unknowns and synthetic checks still needed. No package installation, live probes, operational data, production edits, implementation specs or owner decisions. Keep the calendar conversation independent of background work.

## Local state

Resume on `planning/engineering-hardening`. Use repo-toolkit for repository chores. For parallel writers, commit the approved research tickets and dependencies first, verify a clean checkout, then explicitly request an isolated worktree per researcher from the same committed baseline. Keep the main planning checkout for the parent. Update or retire this resume point when the active claim or research plan changes.
