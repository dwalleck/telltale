# 10: Read the active sprint's development links at every sync

**What to build:** At every sync, read again the development links and commits of every issue in the active sprint, whether or not its `updated` time has moved (owner decision D159). Every other issue keeps D137's rule: it is read again when `updated` moves, and every issue at a `backfill`.

**Blocked by:** None.

**Status:** resolved

## Why

D137 reads an issue's development links and commits again only when the issue's `updated` time has moved, and for every issue at a `backfill`. The check of 2026-11-30 in a connected environment (`docs/runbooks/first-commit-jira-link-update-check.md`, part 1) found that Jira Cloud moves `updated` for neither, on GitHub, the only host connected to the site:

- 14 pull requests opened after their issue's last change (13 on 3 open issues, 1 on a done issue) left `updated` at that change, and no history entry was written.
- 58 commits that name their issue, authored after its last change on 13 open and done issues, left `updated` at that change too.

So a pull request or a commit linked after an issue last changed is not seen until the next `backfill`. In the issues read this was common for open issues, where commits are pushed while the issue sits in one status, and rare for done ones.

The owner decided on 2026-11-30 (D159):

- Only the active sprint counts. Future sprints are not included.
- An issue whose sprint has closed is not read again under this rule. A link made after its sprint closed waits for a `backfill`, as today.
- The cost is accepted: a summary request, and a detail request for each kind of link Jira lists, for every issue of the active sprint at every sync.

The owner chose this over keeping D137 and running `backfill` before a report, and over asking only about the delivered issues of the sprint being reported.

Example, on synthetic data: FAKE-3 is in the active sprint 42 and moves to a work status on Monday. A developer opens a pull request with FAKE-3 in its title on Tuesday. Jira lists it, but FAKE-3's `updated` stays at Monday. Today the sync on Wednesday does not ask about FAKE-3, and the pull request is missing until FAKE-3 next changes. Under D159 the Wednesday sync asks about FAKE-3 because sprint 42 is active, and stores the pull request. After sprint 42 closes, a pull request linked to FAKE-3 on a later day waits for a `backfill`.

## Acceptance criteria

- [x] At every `sync` and `run`, each issue in the active sprint, as the board's sprints are read in that same command, has its development links and commits read again, whatever its `updated` time and whatever the store holds for it.
- [x] An issue in no active sprint keeps D137's rule unchanged: it is read again when `updated` has moved since its links were read, and every issue at a `backfill`. That covers an issue of a future sprint, of a sprint that has closed, and one that is in no sprint.
- [x] With no active sprint, a sync asks about no more issues than it does today.
- [x] D140's and D153's bounds, and D154's and D156's rules for a refusal or a give-up, apply to these issues as to any other. An unchanged issue of the active sprint whose answer is refused keeps what the store held for it.
- [x] The README, the report's notes that links and commits are "as of each issue's last change", and the console are true under the new rule. For an issue of the active sprint they say that its links are as of the last sync. For any other issue they say that a link made after its last change, or after its sprint closed, is seen at the next `backfill`.
- [x] Tests that were red first: the example above over two syncs, for a pull request link and for a commit; the same issue after sprint 42 has closed, which is not asked about again; an issue of a future sprint, which is not asked about again; a sync with no active sprint. The README and the collector's messages are true on each path.
- [x] Tests use TUnit, and all fixtures are synthetic.

## Known limit

How long Jira takes to show a new link is not known; parts 2 and 3 of the runbook are still open. A sync in that gap sees nothing, and the next sync catches the link while the sprint is still active.

## Comments

### 2026-11-30 — Built

Built on branch `followups/fc-09-10`, cut from `main` at `cecc6d6`, after ticket 09. This ticket's commits: `3ff6f20`, `0d942cc`, `7d6cb30`; the fixes after its review: `dae20e4`, `7c70208`. Full check at `928de80`: build with no warnings, Core 350 passed, Pipeline 1651 passed, format, line endings and SQL line endings pass.

**How each criterion was met**

- *Every issue of the active sprint, at every `sync` and `run`.* Its links and commits count as not current whatever its update time. The active sprint is a sprint whose stored state is active; every command that reads Jira writes the board's sprints, with their states, before the links step, so it is the state that same command read. An issue is in the sprint while its stored Sprint field lists it. The report reads the same data, so the two agree.
- *Other issues keep D137.* An issue of a future sprint, of a closed sprint, or of no sprint is asked again only when its update time moves, and every issue at a `backfill`.
- *No active sprint, nothing more is asked.* Tested.
- *Bounds and keep rules.* D140, D153, D154, D156 and D160 apply to these issues through the same loop.
- *README, report notes and console.* The notes state the whole rule; the clause on the active sprint is written only while a sprint is active. Whole sections with and without an active sprint were read through.
- *Tests.* `ActiveSprintDevelopmentLinkTests`, each red first.

**Cost.** For an active sprint of N issues: N summary requests, plus one detail request for each kind Jira lists and each connected tool. With GitHub the only connected tool, between N and 3N requests a sync. An issue asked about anyway is not asked twice.

**Readings the owner decided (D163).** An issue of the active sprint has its links as of the last sync or backfill that read them; a new link to it is seen at a later sync while it is in the active sprint, Jira's delay allowing; another issue's new link is seen at the next backfill at the latest; a sprint the board no longer lists keeps its last stored state until a backfill; parallel active sprints all count; an active sprint with no start date gets no clause in the report.

**Review.** The ticket review (medium) found 4 points, none medium or higher, all fixed (two of them in ticket 09's code: see its comment).

**Mutation records.** 10-m1 to 10-m4, all red.

**Still open, in a connected environment.** `docs/runbooks/connected-environment-checklist.md` step 3a: whether completing a sprint moves a carried-over issue's update time. If it does not, an issue that runs on into the next sprint is not counted in the active sprint until it changes or a backfill runs. Parts 2 and 3 of `docs/runbooks/first-commit-jira-link-update-check.md` (how long Jira takes to list a new link) are open too.

**Decisions:** D137, D159, D163.
