# Connected environment checklist

What is waiting to be checked on the work machine, in the order to do it, and which document holds each step. This page says what and when; each linked document says how. Keep it current: when a step is done, its document records the answers and this page says so.

**Rules, as in every runbook:** run from the work folder, not from the clone. The tool only reads from Jira, GitHub and Azure DevOps; two steps of the link-update check open one draft pull request and push one commit to a throwaway branch, and say so. Results stay on the work machine. What comes back to the repository is each runbook's answer table (yes, no, numbers and field names) and ticked boxes with comments, never issue keys, repository names, people, pull request numbers, SHAs or dates of the team's work.

## What has met the real systems so far

| Part | Checked on the real systems | Still open |
| --- | --- | --- |
| Jira path | The first real run (`.scratch/jira-flow-report/issues/13-first-real-run-in-a-connected-environment.md`): `discover`, secrets, a backfill and a report worked through the organization's proxy. The second session (2026-11-30) answered 16 of the edge checks and found the cause of the Sprint-history warning: Jira wrote one Sprint move twice | 6 checks in that ticket: throttling without `Retry-After`, the tool's first-call messages, the three Windows secret store items, and a store's refusal under other settings |
| Pull request timing | Against GitHub and Azure DevOps with `pr-timing-real-host-check.md`, and the reopening and throttling checks with `pr-timing-reopening-host-check.md`; both answer tables are filled in | A reopening seen by the tool itself (none came up), and the leftovers in step 5 below |
| First commit evidence | `first-commit-real-host-check.md`, every step, and part 1 of `first-commit-jira-link-update-check.md`; both answer tables are filled in. Linking does not move an issue's update time on GitHub: ticket 10 of `.scratch/first-commit-start/` | A GitHub pull request of more than 250 commits, whether a push moves `updated_at`, and parts 2 and 3 of the link-update check (open and incomplete: they write, and a safe way to run them is still to be found), and whether a sprint's close moves a carried-over issue's update time (step 3a) |

## 0. Upgrade once, to the current `main`

**Done on 2026-11-30, passed.** The command did not refuse, and every Jira and pull request figure matched the reference. Besides ADR-0009's changes, three notes under the pull request tables were worded differently ("rows", and "History not read" now adds that no first code review was collected before). That wording came in with the reopening work, which the old build predates, and changes no figure.

The connected environment's build predates several merged changes: the reopening work, the removal of the minimum group size (ADR-0009) and the first commit evidence. One upgrade to the current `main` brings all of them, and every check below then runs on that one build. Step 1 of each runbook below is done here, once.

1. Copy the store: `Copy-Item data\telltale.db data\telltale.before-upgrade.db`.
2. With the build you have now, write a reference report for a completed sprint and keep it: `telltale report --sprint <id>`, then copy `reports\sprint-<id>.md` to `reports\sprint-<id>.before.md`.
3. Delete the `minimumGroupSize` setting from `telltale.json`, if the file has it. The setting no longer exists, and every command refuses a file that still has it, with a message that says to delete it.
4. Publish `main` into a **new** install folder, so the old build stays usable:
   ```
   git fetch origin
   git switch main
   git pull --ff-only
   dotnet publish src/Telltale.Cli -c Release -o <new install folder>
   ```
5. `<new>\telltale run --sprint <id>` for the same sprint, with `firstCommitEvidence` not in the file yet. `run` reads the hosts, derives again (a store from an earlier build needs that once) and writes the report.

**Pass, all of these:**

- The command does not refuse. A store filled before the reopening work records no host address and is accepted as it is.
- Every Jira figure in the new report is the one in the reference. The pull request figures are too, unless a pull request was reopened since the reference was written: the reopening work reads reopenings now.
- The text differs only where ADR-0009 changed it: no line about the minimum group size under the heading, and the method note says that no person is named and that person fields are hashed.

If a figure differs and no reopening explains it, stop and bring back which table and that it differs, not the figure.

**Rollback** at any point: restore the copied store and go back to the old install folder. The upgrade adds the migrations the connected environment's build does not have yet, up to `0018`; the old build has not been tried on a store they were applied to, which is why the store is copied first.

## 1. Reopened pull requests and throttling

**Done on 2026-11-30.** Answer table filled in. Step 3 was skipped: no reopening came up between syncs.

[`pr-timing-reopening-host-check.md`](pr-timing-reopening-host-check.md), steps 2 to 5. Its step 1 is step 0 here. It reads with the setting `firstCommitEvidence` off, so do it before step 2 turns that on.

It checks how GitHub's issue events show a reopening, whether Azure DevOps records a reactivation in a pull request's threads, and what a throttled Azure DevOps answer carries. Bring back its answer table.

## 2. First commit evidence against the real hosts

**Done on 2026-11-30.** Answer table filled in. Step 4c passed: Jira Cloud's answer for an issue's commits has the shape the tool reads. Not seen: a GitHub pull request of more than 250 commits. A push to an open pull request was not tried.

[`first-commit-real-host-check.md`](first-commit-real-host-check.md). Its step 1 is step 0 here. Do its steps 2 to 4, which look at the hosts' answers without the tool, before its step 5, which turns the setting on and runs the tool.

The riskiest single answer is its step 4c: the shape of Jira Cloud's answer for an issue's commits, which was built from a document for Jira Data Center (owner decision D141). If that shape differs, the pull request links still work, and every `sync` and `run` ends with an error for the commits until the tool is corrected (D145, D153). Bring back its answer table.

## 3. Does linking a pull request or a commit move an issue's update time?

**Part 1 done on 2026-11-30: no, for both, on GitHub.** Ticket 10 of `.scratch/first-commit-start/` holds the follow-up. **Parts 2 and 3 are open and incomplete:** they write to a repository, and a safe way to run them is still to be found. They would give the minutes until Jira shows a link and whether closing a pull request moves the time.

[`first-commit-jira-link-update-check.md`](first-commit-jira-link-update-check.md). Part 1 only reads. Part 2 opens and closes one draft pull request, and part 3 pushes one commit to a throwaway branch, each against an issue you may change freely.

The tool read an issue's development links again only when the issue's update time moved (D137; after this check, D159 added every issue of the active sprint at every sync). If linking does not move it, a link made after an issue's last change waits for a `backfill` (since D159, for an issue in no active sprint). Bring back its answer table.

## 3a. Does a sprint's close move a carried-over issue's update time?

**Not run.** Added on 2026-11-30, after the review of ticket 10. It only reads.

The tool knows which sprint an issue is in from the issue's stored Sprint field, and fetches an issue again only when its update time moves. When a sprint is completed, Jira moves its unfinished issues into the next sprint. If that move does not change their update time, a carried-over issue is not counted in the new active sprint until it changes for another reason or a `backfill` runs, so D159 misses exactly the issues that run on.

1. Pick a sprint that was completed with unfinished issues moved into the next sprint, and one of those issues.
2. Read when the sprint was completed: `https://<site>/rest/agile/1.0/sprint/<sprint id>`, field `completeDate`.
3. Read the issue: `https://<site>/rest/api/3/issue/<KEY>?fields=updated,<sprint field id>&expand=changelog`. The Sprint field's ID is the one in `telltale.json`.
4. Compare `updated` with `completeDate`, and look in `changelog.histories` for a Sprint entry at the completion.

**Pass:** `updated` is at or after the completion, and the changelog has a Sprint entry for the move. If not, open a ticket: the tool would need to learn the active sprint's issues from the sprint itself rather than from each issue's stored Sprint field.

| Question | Answer |
| --- | --- |
| Does completing a sprint move a carried-over issue's `updated`? | |
| Is the move in the issue's changelog as a Sprint entry? | |

## 4. Leftovers of the first Jira run

**Mostly done on 2026-11-30.** The three items below and 13 more are answered in the ticket's comment of that date. Still open: throttling, the tool's first-call messages and the Windows secret store.

[`.scratch/jira-flow-report/issues/13-first-real-run-in-a-connected-environment.md`](../../.scratch/jira-flow-report/issues/13-first-real-run-in-a-connected-environment.md), section "Handed over by the resolved tickets". Each box says what to look at. Most worth doing first:

- whether the bulk changelog, filtered by field ID, returns old history items that have no field ID: if it does not, old status and Sprint history is missing without a sign;
- whether every fetched issue gets its history after a backfill;
- the cause of the Sprint-history consistency warning the first run printed (the ticket's comment of 2026-11-12).

The rest are collection paging, story point history, `discover`'s field detection and messages, and the Windows secret store. Tick each box and add a comment with no real identifiers.

Two items of that ticket name the minimum group size, which no longer exists (ADR-0009): the team-size rule for baseline sprints, and bot accounts counting toward the group size. Neither needs checking any more.

## 5. Leftovers of the pull request timing check

**In part on 2026-11-30.** On GitHub, `updated_at` was at or after the last review on all 35 reviewed pull requests of the pilot repository, and on all 4 whose last activity was a review. The rest below is still open.

Left open by the answers of `pr-timing-real-host-check.md` (tickets 03 and 05 of `.scratch/github-pr-timing/`). None blocks anything; do them when a wider read is run anyway:

- GitHub: that a review moves `updated_at` was seen on one pull request; check a few more. A backfill wider than the pilot repository and start date was not tried, and no rate-limited answer was seen.
- Azure DevOps: the vote time was not checked against an independent clock, nothing closed before early January 2026 was looked at, and some text comments had no `isDeleted` (the tool takes a missing flag for not deleted).

## 6. Research, when it is planned

[`.scratch/github-pr-timing/issues/02-time-in-pr-and-first-review-from-the-pull-requests-alone.md`](../../.scratch/github-pr-timing/issues/02-time-in-pr-and-first-review-from-the-pull-requests-alone.md) is a research ticket on real data, waiting for a human: why pull requests do or do not lead to a Jira issue, the owner's hypothesis about the repository migration, and how to tell the team's pull requests from other teams' in a shared repository. Pull request timing and the first commit evidence were built since it was written, so read it against them first. Its rules for real data are in `docs/agents/research-spikes.md`.

## After the session

- Each runbook's answer table filled in, and ticket 13's boxes ticked, in one commit with no real data.
- A "no" in any answer table becomes a ticket, as each runbook's last section says.
- Update the table at the top of this page.
