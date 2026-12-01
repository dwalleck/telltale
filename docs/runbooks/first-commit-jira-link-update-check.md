# Runbook: does linking a pull request move a Jira issue's update time?

The first-commit evidence read an issue's development links from Jira again only when the issue's `updated` time had moved since they were last read, and for every issue after a `backfill` (owner decision D137). That was right if Jira moves `updated` when a pull request is linked to the issue, and no document said whether it does. If it did not, a link made after an issue last changed was not seen until the next `backfill`, and the report's coverage read `complete` meanwhile. Part 1 found that it does not (the answers below). Since then the tool also reads the links again at every `sync` for every issue of the active sprint (owner decision D159, ticket 10); for an issue in no active sprint a link made after its last change still waits for the next `backfill`.

This runbook finds out, on the work machine, against the real Jira. It is about Jira's behaviour, so no run of the tool is needed for the answer.

**Rules for this run**

- Results stay on the work machine. What comes back to the repository is the answer table at the end: yes, no, a number of minutes. No issue keys, project keys, repository names, people or dates.
- Part 1 only reads. Part 2 has you open and close one draft pull request by hand, and part 3 push one commit to a throwaway branch; the tool writes nothing.
- `<site>` is the Jira site's address and `<KEY>` an issue key. Read both from your own notes; write neither down here.

## What "moved" means

Open this address in a browser where you are signed in to Jira:

```
https://<site>/rest/api/3/issue/<KEY>?fields=updated,status&expand=changelog
```

- `fields.updated` is the time the tool compares.
- `changelog.histories` lists the recorded changes, each with a `created` time. A comment or a work log also moves `updated` and is not in this list, so look at the issue's Comments and Work log tabs too.

## 1. Look at issues you already have (reads only)

Find two or three delivered issues whose development panel shows a pull request that was opened **after** the issue's last change of any kind: after its last history entry, its last comment and its last work log. The likeliest are issues that were closed first and got a follow-up pull request later.

For each, compare three times: the pull request's opening time (from its page), the issue's last change of any kind, and `fields.updated`.

- **Moved:** `updated` is at or after the pull request's opening time, and later than the issue's last change.
- **Not moved:** `updated` equals the issue's last change and is earlier than the pull request's opening time.
- **Cannot tell:** something else changed the issue after the pull request was opened.

If every issue you find is "cannot tell", or you find none, go on to part 2. If you have at least two clear answers that agree, part 2 is optional.

## 2. Try it (one draft pull request)

Use an issue you may change freely and a repository that is connected to Jira. Do it once for an issue that is still open, and once for an issue in a done status, which is the case that matters most: a pull request linked after delivery.

1. Read the issue's `updated` and note it on the work machine.
2. Wait two minutes, so that the times cannot be confused.
3. Open a draft pull request from a throwaway branch, with the issue's key in the pull request's title. Change nothing in Jira yourself.
4. Reload the issue until its development panel shows the pull request. Note how many minutes that took.
5. Read `updated` again, and look at `changelog.histories` for a new entry.
6. Close the draft pull request and delete the branch.
7. Read `updated` once more: does closing the pull request move it?

If the repository is on Azure DevOps, or both hosts are connected, repeat steps 1 to 7 there: the two integrations need not behave alike.

## 3. The same question for a commit

Jira also lists commits on an issue, and the tool reads those by the same rule: again when the issue's `updated` time has moved, and at every `backfill`. Whether a commit that names an issue moves that time is not documented either.

1. Read the issue's `updated` and note it. Wait two minutes.
2. On the throwaway branch of part 2, or a new one, push one commit whose message holds the issue's key. Open no pull request for it.
3. Reload the issue until its development panel shows the commit. Note how many minutes that took.
4. Read `updated` again.
5. Delete the branch.

If part 1 turned up an issue whose panel shows a commit made after the issue's last change of any kind, it answers this without a push: compare the commit's time, the issue's last change and `updated`, as for a pull request.

## Answer table

Bring back only this table.

| Question | GitHub | Azure DevOps |
| --- | --- | --- |
| Does `updated` move when a pull request is linked to an open issue? | No: 13 pull requests on 3 issues, each opened after the issue's last change, and `updated` stayed at that change. | Not connected to this Jira site. |
| Does `updated` move when a pull request is linked to an issue in a done status? | No: 1 pull request on 1 issue, opened 0.7 hours after the issue's last change. | Not connected. |
| Is a history entry written for the link? | No: no change was recorded after any of those links. | Not connected. |
| Minutes until the development panel showed the pull request | Not measured (part 2 not done). | Not connected. |
| Does closing the pull request move `updated`? | Not measured (part 2 not done). | Not connected. |
| Does `updated` move when a commit that names the issue appears in its development panel? | No: 58 commits on 13 issues, open and done, authored after the issue's last change, and `updated` stayed at that change. | Not connected. |
| Minutes until the development panel showed the commit | Not measured (part 3 not done). | Not connected. |
| Which part gave the answer (1, 2, 3 or several) | 1, for both questions. "Last change" took in the history, comments and work logs. | |

## What follows from the answers

- **Yes for a done issue, on every connected host:** D137's rule is sound. Record the answer beside D137 in `docs/decisions.md`. Nothing changes in the tool.
- **No for a done issue, on any connected host:** a link made after delivery waits for a `backfill`. Until the rule is changed, run `backfill` before any report whose first-commit figures matter. Open a ticket to ask about the delivered issues of the sprint being reported at every sync, which costs one request for each such issue.
- **No for a commit:** a commit Jira lists after an issue last changed is not searched for until the next `backfill`, so a candidate may be missing from the third and fourth table. The same remedy holds: `backfill` before a report whose candidates matter, and the same ticket.
- **The panel takes long to show the pull request:** a `sync` that runs in that gap sees the issue without the link. If `updated` moves when the link appears, the next sync catches it; if it moved earlier and not again, treat it as a "no".
