# Handoff

Context carried over from a long planning conversation (claude.ai, Nov 11, 2026) so a Claude Code session can continue it. The next step is to sharpen the design and turn it into a spec, tickets and code.

## What this project is

The project owner (a senior .NET engineer) needs to justify AI plan upgrades to leadership who think in spreadsheets and default to "time saved". The approach: measure structured AI use (the mattpocock/skills workflow) against ad hoc AI use on flow, senior review load, seat value and quality, using Jira, GitHub, local git and agent session logs. This repo is the tool that collects and reports that data.

## Read in this order

1. `reference/GLOSSARY.md` — the project's language. Settled.
2. `reference/adr/` — nine decisions with real trade-offs. Settled unless the owner reopens one. ADR-0009 supersedes ADR-0008 and part of ADR-0003.
3. `docs/context/pilot-plan.md` — the story, the metrics, the evaluation. The "why".
4. `docs/context/system-design.md` — the working technical design and source-system details. The "how", including what is already built.
5. `docs/context/confluence-page.md` — the report layout.
6. `src/Telltale.Core` and `tests/Telltale.Core.Tests` — the code that exists.

## What is open

**Update, Nov 29, 2026:** pull request timing and the first commit evidence are built. Pull request timing was checked against the real GitHub and Azure DevOps (`docs/runbooks/pr-timing-real-host-check.md`, answers recorded on Nov 19), apart from what was added after that check: reopened pull requests and throttling. The first commit evidence has run against synthetic data only. Pull request timing (the `github` and `ado` settings: the waits for a first code review, for a first code approval and for merge, and the pull requests left without a first code review) was specified in `.scratch/github-pr-timing/`. The first commit evidence (the `firstCommitEvidence` setting: the earliest commit author time of a delivered issue's first pull request, beside its first entry into a work status, with why an issue has none, by which route a pull request names it, and what each source was) is specified in `.scratch/first-commit-start/spec.md`, and the owner's decisions made while building it are D117 to D158 in `docs/decisions.md`. Neither changes the pilot's primary definitions or any Jira figure. What is still to be checked in a connected environment, for the Jira path, pull request timing and the first commit evidence, and in what order, is in `docs/runbooks/connected-environment-checklist.md`; see `README.md` for both settings.

**GitHub timing research:** Two read-only spikes in a connected environment are documented in [First-commit starts](../../.scratch/first-commit-start/issues/01-can-jira-links-lead-to-a-first-commit.md) and [PR timing](../../.scratch/github-pr-timing/issues/01-can-github-measure-pull-request-time.md). A linked PR's first author date can reveal work before a brief Jira start; treat commit-to-delivery as a lower-bound second reading, not time spent in Development. For PR open-to-merge, collect directly from GitHub by merge-time sprint and keep Jira linkage for the separate Code Review comparison. The repository and Jira project scopes differ, so define team scope before reporting. When this paragraph was written neither metric was implemented; both are built now (see the update of Nov 29, 2026 above), and the pilot's primary definitions have not changed. Still open: broader first-commit validation, Azure DevOps access and retention, and production linkage and authentication. Index on the executing system: `%LOCALAPPDATA%\Telltale\work\notes\github-timing-session-index.md`.

**Update, Nov 28, 2026:** the privacy stance changed, and the code follows it. The rule is now that no name is stored or shown. Results grouped by person are allowed as pseudonymous results, outside the leadership-facing report, and the minimum group size is removed (ADR-0009, D115): no figure is withheld, no view has a `suppressed` column, and a configuration file that still has `minimumGroupSize` is refused (`.scratch/remove-minimum-group-size/issues/01-no-figure-is-withheld-for-the-number-of-people-behind-it.md`). A store from an earlier build needs one `derive`. No result grouped by person is built or specified, and grouping AI usage by person is undecided.

**Update, Nov 17, 2026:** brief visits can be left out of time in status and of cycle time, and it is built: the optional setting `briefVisitTreatment`. The spec is `.scratch/brief-visit-treatment/spec.md`; the decisions are D83 to D110 in `docs/decisions.md`.

**Update, Nov 13, 2026:** brief status visits are counted, and it is built: the optional setting `briefVisitThresholds` lists statuses and thresholds, and each sprint report's footer says how many issues had a visit to a listed status shorter than its threshold. No existing figure changes. The spec is `.scratch/brief-status-visits/spec.md`; the decisions are D58 to D63 and D71 to D80 in `docs/decisions.md`.

**Update, Nov 13, 2026:** the minimum group size is a configuration setting, and it is built: `minimumGroupSize`, five and three by default, zero turning a check off. The spec is `.scratch/optional-suppression/spec.md`; the decision is ADR-0008, which amends ADR-0003. (Removed on Nov 28, 2026: see above.)

**Update, Nov 12, 2026:** the first spec is built and merged. The Jira path works end to end against synthetic fixtures: `discover`, `secrets set`, `backfill`, `sync`, `derive`, `report`, `run` and `query` (see `README.md`). The owner's decisions made while building it are in `docs/decisions.md`. The next step is ticket 13, the first run against the real Jira in a connected environment: `.scratch/jira-flow-report/issues/13-first-real-run-in-a-connected-environment.md`. Start there.

**Status-duration quality investigation, Nov 12, 2026:** [Status-duration quality handoff](status-duration-quality-handoff.md) records the implemented total-business-days column, interpretation pitfalls found during local report investigation, evidence consistent with late Jira status updates, and the unresolved anomaly-detection and PR-based timing design. It contains no operational report values or real identifiers. Read it before changing duration eligibility or adding fallback measurements.

**Update, Nov 11, 2026:** a grilling session settled the Scope, Definitions and Implementation items below; the answers are in `reference/GLOSSARY.md`, ADR-0002, ADR-0003 and `system-design.md`. The first spec is the Jira path end to end. What remains open: the deployment's facts (found by `discover` in a connected environment), the Kiro session details (first ticket of the sessions spec), the table schema (for the spec), and three owner tasks: the volunteers' consent to cohort reporting, the baseline sprint list, and the date the success criteria go to leadership.

The original list, kept for the record:

**Scope**
- What does the first spec cover? Recommendation: the Jira path end to end as a tracer bullet (collector → raw tables → derived intervals → time in status and cycle time per sprint → a plain report), then later specs for GitHub review metrics, sessions, quality guardrails, Confluence publishing, and the replay benchmark.

**Definitions to confirm**
- Cycle time start and end (the glossary says in-progress category → done category; confirm against the team's workflow).
- Which statuses map to which category, and whether "Blocked" is its own category.
- Review round, when a reviewer leaves several reviews before the author pushes.
- Rework: lines changed again by anyone, or only outside the original PR's author?
- Linked bugs: which Jira link type connects a bug to the issue that caused it?
- Baseline window: how many sprints before the evaluation.

**Facts to discover (look up, don't ask)**
- Where Kiro stores session logs and what they contain; whether skill invocations are detectable. Blocks the exporter.
- Jira site, boards and projects in scope; Sprint and story point field IDs.
- GitHub cloud or Enterprise Server; token type allowed (PAT vs. GitHub App).
- Confluence space and page; API token scope.
- The organization's holiday list.

**Implementation choices**
- CLI parser (System.CommandLine vs. Spectre.Console.Cli).
- Secrets provider (Credential Manager vs. DPAPI file).
- Schema for raw and derived tables.

## Suggested skills, in order

1. `/grill-with-docs` — interview on the open frontier above, updating `reference/GLOSSARY.md` and `reference/adr/` as terms and decisions settle.
2. `/to-spec` — **in the same session** as the grilling, since it synthesizes the current conversation. Publishes to `.scratch/<feature>/spec.md`.
3. `/to-tickets` — vertical slices with blocking edges, one file per ticket under `.scratch/<feature>/issues/`.
4. `/implement-spec` — integration branch, one implementer subagent per ticket using `/tdd`, then `/code-review`.

## Other artifacts (outside the repo)

- Planning doc (claude.ai Docs); its content is in `pilot-plan.md`.
- Design canvas (claude.ai); its layout is in `confluence-page.md`.
