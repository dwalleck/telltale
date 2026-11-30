# 10: See development links made after an issue's last change

**What to build:** At every sync, read again the development links and commits of every issue in an open sprint, whether or not its `updated` time has moved (owner decision D159). Issues outside open sprints keep D137's rule: they are read again when `updated` moves, and every issue at a `backfill`.

**Blocked by:** None.

**Status:** ready-for-human, until the open points below are answered.

## Why

D137 reads an issue's development links and commits again only when the issue's `updated` time has moved, and for every issue at a `backfill`. The work-laptop check of 2026-11-30 (`docs/runbooks/first-commit-jira-link-update-check.md`, part 1) found that Jira Cloud moves `updated` for neither, on GitHub, the only host connected to the site:

- 14 pull requests opened after their issue's last change (13 on 3 open issues, 1 on a done issue) left `updated` at that change, and no history entry was written.
- 58 commits that name their issue, authored after its last change on 13 open and done issues, left `updated` at that change too.

So a pull request or a commit linked after an issue last changed is not seen until the next `backfill`, while the report's "What was read" table says the links are held for every issue. The README and the report already say that links are as of each issue's last change, so nothing printed is false. The gap is how often it happens: in the issues read it was common for open issues, where commits are pushed while the issue sits in one status, and rare for done ones.

Example, on synthetic data: FAKE-3 is in the open sprint 42 and moves to a work status on Monday. A developer opens a pull request with FAKE-3 in its title on Tuesday. Jira lists it, but FAKE-3's `updated` stays at Monday. Today the sync on Wednesday does not ask about FAKE-3, and the pull request is missing until FAKE-3 next changes. Under D159 the Wednesday sync asks about FAKE-3 because sprint 42 is open, and stores the pull request.

The owner chose this over two alternatives (2026-11-30): keeping D137 and running `backfill` before a report, and asking only about the delivered issues of the sprint being reported. It costs requests (a summary and up to one detail request per kind of link, for each issue of an open sprint, at every sync) for the most up-to-date figures.

## Open points

- Which sprints count as open: the active sprint only, or future sprints too.
- An issue delivered in a sprint that has since closed is in no open sprint, so a pull request linked to it after that waits for a `backfill`, as today. Whether that is accepted, or whether such issues are read again for some time after their sprint closes.
- How long Jira takes to show a new link (parts 2 and 3 of the runbook, still open): a sync in that gap sees nothing, and the next one catches it under D159 while the sprint is open.

## Acceptance criteria

To be written once the open points are answered. They will cover at least: the issues of an open sprint are asked about at every sync, with D140's and D153's bounds counting them as today; issues outside open sprints keep D137's rule; the README, the report's notes on links being "as of each issue's last change", and the console are true under the new rule; tests that were red first, with synthetic fixtures and TUnit.
