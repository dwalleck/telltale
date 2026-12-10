# Runbook: checking first-commit evidence against the real hosts

First-commit evidence (merged to `main` in pull request 9) was built and tested against synthetic hosts only. Every answer it reads from GitHub, Azure DevOps and Jira's development panel is in a shape taken from documentation, and for Jira Cloud partly from a document written for Data Center (owner decisions D121 and D141). This runbook is the first run against the real hosts, on the work machine. Two rules of the feature rest on what it finds: what counts as a commit history that cannot be shown to be whole (D126), and what Jira's answers for an issue's pull requests and commits look like.

It follows `pr-timing-real-host-check.md`, whose checks passed. Start from `connected-environment-checklist.md`: its step 0 upgrades once to the current `main` and does this runbook's step 1, and its step 1 runs `pr-timing-reopening-host-check.md` before this one.

**Rules for this run**

- Run from the work folder, not from the clone, as always.
- The tool only reads. Nothing here writes to Jira, GitHub or Azure DevOps.
- Results stay on the work machine. What comes back to the repository is the answer table at the end: yes, no, numbers of commits and field names. No issue keys, repository names, people, pull request numbers, SHAs or dates.
- The commands are PowerShell. `<...>` marks a value to fill in.
- Do steps 2 to 4 before step 5: they look at the hosts' answers without the tool, so a wrong shape is found before the tool has stored anything.

## 1. Before touching anything

1. Copy the store: `Copy-Item data\telltale.db data\telltale.before-first-commit.db`.
2. With the build you have now, write a reference report for a completed sprint and keep it: `telltale report --sprint <id>`, then copy `reports\sprint-<id>.md` to `reports\sprint-<id>.before.md`.
3. Publish `main` into a **new** install folder, so the old build stays usable.

Rollback at any point: restore the copied store and go back to the old install folder. The branch adds migrations `0015` to `0018`.

## 2. GitHub: a pull request's commits

Pick three pull requests: an ordinary merged one, one that was squash-merged with its branch deleted, and one that was closed without a merge. If the repositories have one, add the pull request with the most commits you can find.

```
gh api --hostname <host> "repos/<owner>/<repo>/pulls/<n>/commits?per_page=100" --paginate --jq 'length'
gh api --hostname <host> "repos/<owner>/<repo>/pulls/<n>/commits?per_page=100" --jq '.[0] | {sha: (.sha | length), author: .commit.author, top_author: (.author != null)}'
gh api --hostname <host> "repos/<owner>/<repo>/pulls/<n>" --jq '{commits, head_ref: (.head.ref != null), head_repo: (.head.repo != null), updated_at}'
```

**Pass, all of these:**

- The commits are listed for all three, also after the branch was deleted and after a squash merge. A squash-merged pull request lists the commits that were on its branch, not the one squashed commit.
- Each commit has `commit.author.date`, a time in UTC to the second. Note whether `commit.author` is ever null.
- `sha` is 40 characters.
- `head.ref` is there for every pull request, also for a deleted branch. Note whether `head.repo` is null for a pull request from a deleted fork.
- For the long pull request: the pull request's own `commits` number against the summed `length`. The tool treats a list of exactly 250 as cut short (D126). **Record:** what the list gives when `commits` is over 250, and whether it is ever exactly 250 for a pull request with exactly 250.

Then the question behind when the tool reads commits again:

- Push a commit to an open pull request of your own, or find one that got a commit recently, and compare `updated_at` before and after. **Pass:** a push moves `updated_at`. If it does not, the tool misses commits added to an open pull request until something else changes it.

## 3. Azure DevOps: a pull request's commits

Set up one read with a personal access token (Code, Read), as in the first runbook:

```
$pat = Read-Host -AsSecureString "ADO token" | ConvertFrom-SecureString -AsPlainText
$auth = @{ Authorization = "Basic " + [Convert]::ToBase64String([Text.Encoding]::ASCII.GetBytes(":$pat")) }
$base = "https://dev.azure.com/<organization>/<project>/_apis/git/repositories/<repository>"
```

**3a. The shape.** Pick a completed pull request, an abandoned one and an open one.

```
$r = Invoke-WebRequest -Headers $auth "$base/pullRequests/<n>/commits?`$top=100&api-version=7.1"
$body = $r.Content | ConvertFrom-Json
$body.PSObject.Properties.Name
$body.value.Count
$body.value[0] | Select-Object @{n='idLength';e={$_.commitId.Length}}, @{n='authorDate';e={$_.author.date}}
$r.Headers.'x-ms-continuationtoken'
```

**Pass, all of these:**

- The answer is an object with `count` and `value`, and `value` holds the commits.
- Each commit has `commitId` of 40 characters and `author.date`. Note the form of the date and whether `author` or its date is ever missing.
- The commits are listed for the completed and the abandoned pull request, also when the source branch was deleted.

**3b. Paging, on which D126's rule rests.** Find the pull request with the most commits you can. Ask with a small `$top`, so that paging shows without needing a very long one:

```
$r = Invoke-WebRequest -Headers $auth "$base/pullRequests/<n>/commits?`$top=5&api-version=7.1"
($r.Content | ConvertFrom-Json).value.Count
$r.Headers.'x-ms-continuationtoken'
```

- **Pass:** with more than 5 commits the answer holds exactly 5 and carries an `x-ms-continuationtoken` header; asking again with `&continuationToken=<that value>` gives the next 5; the last answer carries no token.
- **Record:** whether `$top=100` gives 100 for a pull request with more, and what an answer holds when `$top` is left out. The tool takes a last answer of exactly 100 with no token for a history that may be cut short. That is only safe if the host gives as many as it is asked for.
- **Record:** the form of the token (a number, or something else). It is never printed by the tool. Do not write its value down.

**3c. The list.** For five pull requests of the list the tool already reads:

```
$list = Invoke-RestMethod -Headers $auth "$base/pullrequests?searchCriteria.status=all&`$top=5&api-version=7.1"
$list.value | Select-Object pullRequestId, @{n='hasTitle';e={$null -ne $_.title}}, @{n='hasSourceRef';e={$null -ne $_.sourceRefName}}
```

- **Pass:** every entry has `title` and `sourceRefName`, also for a pull request whose source branch was deleted. The tool reads a missing one as "no key by that route", so a "no" here is not an error, but it means that route finds nothing for such pull requests.

## 4. Jira: the development panel's endpoint

This endpoint is internal to Atlassian and has no public description for Cloud. Open each address in a browser where you are signed in to Jira. `<id>` is an issue's numeric ID: `https://<site>/rest/api/3/issue/<KEY>?fields=updated` shows it as `id`.

Pick four issues: one with a pull request and commits, one with commits and no pull request, one with nothing in its development panel, and one whose pull request is in a repository the tool is not configured for.

**4a. The summary.**

```
https://<site>/rest/dev-status/latest/issue/summary?issueId=<id>
```

**Pass, all of these:**

- The answer has `errors`, `configErrors` and `summary`.
- `summary.pullrequest` and `summary.repository` are both there, **also for the issue with nothing**, each with `overall.count` and `byInstanceType`.
- The names under `byInstanceType` are the connected tools (such as `GitHub`). **Record:** the names, since they are what the next request is asked under.
- **Record:** what `errors` and `configErrors` hold for an ordinary issue (empty lists, or something else). The tool takes a non-empty one for an answer that is not whole.

**4b. The pull requests.** For each name under `summary.pullrequest.byInstanceType`:

```
https://<site>/rest/dev-status/latest/issue/detail?issueId=<id>&applicationType=<name>&dataType=pullrequest
```

**Pass, all of these:**

- The answer has `detail`, a list; each entry has `pullRequests`, a list; each pull request has `url`.
- `url` is the pull request's web address. **Record its form** for each host, with the names replaced: for GitHub the tool expects `https://<server>/<owner>/<name>/pull/<n>`, and for Azure DevOps the organization's address (or its older address on `visualstudio.com`), the project, `_git`, the repository, `pullrequest` and the number. Any other form on a configured server fails the read of that issue's links, and the console says that the development detail answered in a shape the tool does not understand.
- The issue whose pull request is in an unconfigured repository lists it the same way.

**4c. The commits (D141).** For each name under `summary.repository.byInstanceType`:

```
https://<site>/rest/dev-status/latest/issue/detail?issueId=<id>&applicationType=<name>&dataType=repository
```

**Pass, all of these:**

- The answer has `detail`, a list; each entry has `repositories`, a list; each repository has `commits`, a list; each commit has `id`.
- `id` is the whole SHA: 40 characters (or 64), not the short `displayId`.
- **Record:** for an issue you know has many commits, whether every one is listed or the list stops at some number, and what `summary.repository.overall.count` counts (commits or repositories). The tool would take a cut list for all of them.

If 4c fails and 4b passes, the tool still works for pull request links: once three or more issues have commits, every `sync` and `run` then ends with an error for the commits alone, whatever other issues it asks about (owner decisions D142, D145 and D153; with one or two such issues they end without one and those issues' sprints are marked as read in part), `run` still writes its report, and the commit candidates are not to be relied on until the tool reads the real shape.

**4d. An unknown issue.** Ask the summary for an ID that does not exist. **Record:** the status code and whether the body is JSON.

## 5. The tool, with the setting on

Only after steps 2 to 4 passed, or with their differences written down.

1. Add to `telltale.json`: `"firstCommitEvidence": { "excludedIssueTypeIds": [ "<the spike type's ID, if the team has one>" ] }`. The README says where a type's ID is found.
2. `<new>\telltale backfill`, before any `sync` or `run`: only a backfill stores every issue's key. **Record:** how long it took, and whether GitHub's limit stopped it (the first read asks for the commits of every stored pull request).
3. `<new>\telltale run --sprint <id>` for the reference sprint.

**Pass, all of these:**

- Both commands end without an error. If one ends with an error about Jira's development links or the commits Jira lists, note which of the two it names; that is step 4's answer showing up in the tool.
- Everything above the "First commit evidence" section is what the reference report has: `Compare-Object` on the two files shows differences only from that heading on.
- The section's table "What was read" says each source was read, or names the start date you configured.
- The numbers are plausible for a sprint you know: issues with an attributed pull request are not zero, and "Found in several pull requests" is not every issue.
- Neither the report nor `telltale query "SELECT * FROM first_commit_evidence_per_sprint"` shows an issue key, a pull request number or a SHA.
- `<new>\telltale sync` straight after ends without an error and asks far fewer requests than the backfill did.

## Answer table

Bring back only this table.

| Step | Question | Answer |
| --- | --- | --- |
| 2 | Commits listed after a deleted branch, a squash merge and a close without a merge? | Yes. Over 84 pull requests of three repositories, the list matched the pull request's `commits` number on every one, none was empty. 41 squash merges listed their branch's commits, not the squashed one. A deleted branch was found only on closed-unmerged pull requests (2), which listed theirs; no squash merge with a deleted branch was found. |
| 2 | `commit.author.date` there, UTC to the second? Is `commit.author` ever null? | Yes, all `YYYY-MM-DDTHH:MM:SSZ`. `commit.author` never null. The top-level `author` (the GitHub account) was null on 100 commits. `sha` always 40. |
| 2 | What does the list give for a pull request with more than 250 commits? | Not seen: the longest had 148 commits, all listed. |
| 2 | Does a push move `updated_at`? | Not tested with a push. On all 17 open pull requests `updated_at` was at or after the newest commit's time, which agrees with yes. |
| 2 | Is `head.repo` null for a deleted fork, with `head.ref` kept? | No fork pull requests exist. `head.ref` and `head.repo` were there on all 84. |
| 3a | Answer is `{count, value}`? `commitId` 40 characters? `author.date` there? | Yes, on all 300 pull requests read. `author.date` always there, form `YYYY-MM-DDTHH:MM:SSZ`. |
| 3a | Commits listed for completed and abandoned pull requests? | Yes: 254 completed and 43 abandoned, none empty, including 244 whose source branch is deleted. |
| 3b | Is `$top` honoured, and is the token in `x-ms-continuationtoken`? | Yes. A pull request of 527 commits gave 105 answers of 5 and a last of 2, each with the header but the last; the same commits as with `$top=100`. The token is not a number: 81 characters of letters, digits and colons. |
| 3b | How many commits an answer holds with `$top=100`, and with no `$top` | 100 with a token while more remain, for both. |
| 3c | `title` and `sourceRefName` on every list entry? | Yes, on all 300, including the 244 with a deleted source branch. |
| 4a | `summary.pullrequest` and `summary.repository` there for an issue with nothing? | Yes, on all 45 issues read (15 with nothing), each with `overall.count` and `byInstanceType`. |
| 4a | Names under `byInstanceType` | One only: `oAuth-com.github.integration.production`, for both kinds. Azure DevOps is not connected to this Jira site. |
| 4a | `errors` and `configErrors` for an ordinary issue | Empty lists, on all 45. |
| 4b | Form of a pull request's `url`, per host (names replaced) | GitHub: `https://<server>/<owner>/<name>/pull/<n>`, as expected. Azure DevOps: none (not connected). 4 pull requests in repositories the tool is not configured for were listed the same way. |
| 4c | Commits shape as described? `id` the whole SHA? | Yes: `detail[].repositories[].commits[].id`, every `id` 40 characters. |
| 4c | Is every commit of an issue listed? What does `overall.count` count? | Every one, up to the most seen (19). `overall.count` counts commits: it equalled the listed number on all 29 issues with commits. |
| 4d | Status code and body for an unknown issue ID | 400, JSON with `errorMessages` and `errors`. |
| 5 | Backfill time; did GitHub's limit stop it? | 4.5 minutes; no. The `sync` straight after took 10 seconds. |
| 5 | Report unchanged above the section? | Yes: outside the new section, no line differs but the as-of time. Neither the report nor the view shows an issue key, a pull request number or a SHA. |
| 5 | Any error naming Jira's links or commits? Which? | None. `backfill`, `run` and `sync` all ended without an error. |

## What follows from the answers

- **A shape differs in step 4b or 4c:** the tool fails that read and says so; nothing is taken for "no links" or "no commits". Open a ticket with the field names from the table. Until it is fixed, 4b failing means Jira's links attribute nothing, and 4c failing means only the commit candidates are missing.
- **GitHub lists fewer than 250 for a longer pull request, or Azure DevOps does not honour `$top`:** D126's rule is wrong for that host, and a cut history could be taken for whole. Do not rely on a first commit time from a long pull request until a ticket has changed the rule.
- **A push does not move `updated_at`:** commits added to an open GitHub pull request are missed until it changes otherwise. Open a ticket; until then a `backfill` before a report reads them.
- **Everything passes:** record the answers beside D126 and D141 in `docs/decisions.md`. The commit candidates may then be relied on.
