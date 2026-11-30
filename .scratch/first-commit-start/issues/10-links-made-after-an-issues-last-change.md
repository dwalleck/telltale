# 10: See development links made after an issue's last change

**What to build:** To be decided by the owner. The runbook proposes asking Jira about the development links and commits of the delivered issues of the sprint being reported at every sync, which costs one request for each such issue.

**Blocked by:** None.

**Status:** ready-for-human

## Why

D137 reads an issue's development links and commits again only when the issue's `updated` time has moved, and for every issue at a `backfill`. The work-laptop check of 2026-11-30 (`docs/runbooks/first-commit-jira-link-update-check.md`, part 1) found that Jira Cloud does not move `updated` for either, on GitHub, the only host connected to the site:

- 14 pull requests opened after their issue's last change (13 on 3 open issues, 1 on a done issue) left `updated` at that change, and no history entry was written.
- 58 commits that name their issue, authored after its last change on 13 open and done issues, left `updated` at that change too.

So a pull request or a commit linked after an issue last changed is not seen until the next `backfill`, and the report's "What was read" table still says the links are held for every issue. The README and the report already say that links are as of each issue's last change, so nothing printed is false; the gap is how often it happens. In the issues read it was common for open issues (commits pushed while the issue sits in one status) and rare for done ones.

Until this is decided, run `backfill` before a report whose first-commit figures or candidates matter.

## Open points

- Whether to re-read the delivered issues of the reported sprint at every sync, all issues of open sprints, or keep D137 and rely on `backfill`.
- How long Jira takes to show a new link (part 2 of the runbook, not done): a re-read in that gap sees nothing.

## Acceptance criteria

To be written once the owner has chosen.
