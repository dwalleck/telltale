# Jira issue–PR matching and first-commit evidence

Status: ready-for-agent

## Problem Statement

A delivered issue can spend only a few minutes in its first work status even though code was written earlier. Jira records the board history correctly; it does not tell us whether that visit marks the beginning of work. Jira’s Development panel may name a PR, list only a commit in a migrated repository, or contain no usable link. The owner needs to know what the available evidence establishes, for how many issues, without changing Jira cycle time.

## Solution

Add a second reading alongside the board measures. Collect commit evidence on attributed GitHub and Azure DevOps PRs whether or not the issue starts with a brief visit. For a delivered issue, select the earliest-opened attributed PR that opened by delivery, then find its earliest **author** timestamp. Show coverage and compare that timestamp with the first work-status entry for issues whose cycle starts with a brief visit. No result from this feature changes a Jira timestamp, treatment, or cycle-time figure.

## User Stories

1. As a pilot owner, I want to see the number of delivered issues with usable evidence alongside the total, so that I can judge whether the comparison is representative.
2. As a report reader, I want the brief-start subset shown separately, so that I can answer the board-timing question without assuming every issue has this problem.
3. As a collector operator, I want matching to work from either host without a Jira PR link, so that migration gaps do not erase all historical evidence.
4. As a report reader, I want direct links and agreed keys distinguished from commit-only candidates, so that shared history is not presented as proof of attribution.
5. As a report reader, I want abandoned attempts counted, so that the PR that shipped does not hide earlier work.
6. As a report reader, I want all known evidence retained when there are several PRs, so that a single comparison timestamp does not imply there was only one attempt.
7. As a report reader, I want to know when work was observed but the first timestamp is unknown, so that a later readable PR is not mistaken for the start.
8. As a pilot owner, I want pre-creation and post-delivery dates explained, so that unusual chronology is visible rather than silently corrected.
9. As a report reader, I want missing, ambiguous and unreadable evidence separated, so that non-code work and collection failures are not conflated.
10. As a pilot owner, I want Spikes excluded by issue type, so that miscellaneous tasks are not in the comparison denominator.
11. As a participant, I want aggregate output with no issue key, branch or commit in it, so that they cannot be used to identify people through the report.
12. As a Jira-only user, I want existing cycle-time results unchanged, so that enabling another source does not redefine the pilot baseline.

## Implementation Decisions

- **Population.** Start from all delivered non-Spike issues, not just matched issues, and group by delivery sprint. Retain a between-sprints row. Use the configured Spike type ID, not a name or a board filter. No Spike-specific collection is required; incidentally collected host facts need not be deleted. Exclusion applies only to issue–commit reporting, not Jira metrics or independent PR timing.
- **Sources.** Read only configured, approved repositories. Reuse host collection and PR identity from PR timing where available; do not require a submitted review, a merge, or a published PR timing report. Use the internal Jira issue ID for joins; D113 permits storing its key locally for resolution. Match complete Jira keys with token boundaries, including hyphen and underscore separators; never match an issue number prefix. Resolve against the imported project scope. Identify a PR by host, repository and PR identifier, not a live branch; paginated and repeated lookups must not duplicate it.
- **Attribution on both hosts.** An unambiguous key in either the source branch or title, or a Jira Development link naming a specific PR, suffices. If these sources disagree, attribute that PR to neither issue, even if only one key resolves. Descriptions and commit messages are mentions, not assignments. A branch or repository link in Jira is not a PR link. Multiple routes to one PR corroborate it; they do not create more PRs.
- **Shared SHA.** A Jira-linked commit found on a PR creates a candidate even if only one PR contains it. It cannot establish attribution on its own. Preserve corroboration when an independent attribution agrees, and distinguish unique, multiple, absent and unreadable SHA candidates. Neither choose a convenient release PR nor let an unsupported SHA-only candidate displace an independently attributed PR.
- **Evidence versus selection.** Keep available evidence for all attributed PRs, including open, abandoned, merged and post-delivery ones. Choose by PR opening instant, not earliest author date across PRs. Opening exactly at delivery qualifies. An earlier abandoned attempt or a PR merged after delivery can win. Flag a PR opened after delivery and retain its evidence, but never select it, even when its commits predate delivery.
- **Date quality.** For the selected PR use the minimum author timestamp from its complete commit history, never committer, opening or merge time. If history is unreadable, truncated or lacks a usable minimum, keep the issue in coverage but out of the paired comparison. A later attributed PR can establish “work observed by this date,” not the missing first timestamp. If two or more PRs tie for earliest opening, use the shared earliest author timestamp once only if *all* tied histories are complete and agree. Otherwise flag “first PR ambiguous”; never break the tie by PR number.
- **Chronology.** Keep an author date before issue creation unchanged and flag “commit predates issue creation.” If it is after delivery, retain it as evidence, flag “commit after delivery” and omit the comparison; do not clamp, substitute or emit a negative duration. An author date equal to delivery is not after delivery. A commit shows work existed by an instant, not how much effort was spent or whether every inherited commit belongs to the issue.
- **Report.** Give distinct issue counts for source routes (which can overlap), their union, attributed PRs, issues with a PR opened by delivery, and issues with a usable first timestamp. Show why evidence stops short: no match in readable scope, outside scope, candidate only, conflicting attribution, post-delivery PR only, ambiguous first PR, missing history or unusable date. Mark sources not read or failed; never imply a complete search or that an unmatched board issue necessarily involved code. Repeat coverage for the existing brief-start flag, independently of the Jira cycle-time treatment. For paired cases show contributing issues, before/equal/after counts and median signed elapsed offset (commit minus first Jira work-status entry; negative means earlier). Use the original first work-status entry even when treatment excludes the Jira cycle. Never fill a missing pair from board time.
- **Storage and privacy.** Follow ADR-0002: collect selected source facts, rebuild attribution and comparisons, and expose aggregates through metric views. Retain route, PR identity, relevant timestamps and completeness needed to explain a result, not prose, raw payloads or person fields from commit histories. Do not expose issue keys, PR numbers, SHAs or per-issue timelines in reports or owner query. No count, offset or diagnostic is withheld for the number of people behind it: there is no minimum group size (ADR-0009, owner decision D115; changed on 2026-11-28, when this line still applied the configured suppression). Group nothing by person. Use existing secret handling and system proxy/trust; keep company evidence on company systems.

## Owner decisions (2026-11-29)

The spec above left open what a read costs, what is stored, what a backfill and a changed setting do, and several points of the report (`docs/agents/triage-labels.md`). The owner settled them before ticket 02 started. They are in `docs/decisions.md` under the same numbers.

- **D117.** The first-commit evidence is turned on by a setting of its own, which also holds the issue type IDs left out of the comparison (the Spike type), as a list that may be empty. It needs a pull request host. Without the setting nothing new is asked of any host, nothing new is stored, and every report and metric view is byte for byte what it is without it. The setting's name, `firstCommitEvidence` with `excludedIssueTypeIds`, is the run's and not the owner's words.
- **D118.** With the setting on, the Jira issue key is stored again, as a column of `issue` (D113 allows it; D52 stands for a store without the setting). The key is in no metric view, report, message or anomaly line.
- **D119.** A pull request's source branch name and title are read in memory only. What is kept is the keys found, by where each was found. A key is the key of a configured project followed by digits, whatever its case, with a boundary on each side (a hyphen or an underscore after the number ends it; a longer number or a letter does not). The distinct keys found in the branch, the title and Jira's links to the pull request, taken together, must be exactly one: otherwise the attribution is conflicting, also when only one of the keys names a stored issue.
- **D120.** Of a pull request's commit history the store keeps one row per commit, with the commit's SHA and its author time and nothing else: nothing of who wrote or committed it, and no message. The SHA is in no metric view or report.
- **D121.** Jira's development links (the pull requests, and the commits, Jira lists for an issue) are read from the endpoint Atlassian treats as internal and unsupported, because there is no supported one. The owner accepted the risk that it changes without notice. It is read only with the setting on, as a step of its own after Jira's own data is stored, so that its failure loses nothing else: the failure is recorded as that source's state and reported, as a pull request host's is.
- **D122.** A commit history is read for every pull request that has a key in its branch or title or that Jira links to (tickets 02 to 05 and 07). From ticket 06 on it is read for every collected pull request, so that a commit Jira links to can be looked for in every history the store holds, an abandoned attempt's included. The owner accepted the cost: one to three more requests per pull request at the first read. The hosts' own lookups by SHA are not used: they are documented to return merged pull requests only.
- **D123.** Turning the setting on over a store that is already filled needs one `backfill`. Until every stored issue has its key, `derive` refuses and says so.
- **D124.** A host with a start date (`collectFrom`) counts as read in part for a delivery sprint that began before that date. Pairs are still given, and the report says that the first pull request is the first one collected.
- **D125.** The report's section follows the pull request tables. The offset is elapsed hours to one decimal, negative when the commit is earlier than the first Jira work-status entry. Pairs, the before, equal and after counts and the median are given for the issues whose cycle starts with a brief visit, and for no others; coverage is given for all delivered issues and for that subset. A count that rests on a source that was not read reads "not known", never 0. With the setting off, or no host configured, there is no section and the new views have no rows.
- **D126.** A commit history that cannot be shown to be whole is truncated, and its issue stays in coverage with no pair: on GitHub a list of exactly 250 commits, the documented cap; on Azure DevOps a full page with no continuation token. Both rules rest on the vendors' documents and are checked on the work laptop with a runbook after the build, as PR timing was.
- **D127.** Four smaller rules the owner did not object to: a commit dated in the future never moves the as-of time; a history with a commit that has no author date has no usable minimum, and none is taken over the rest; a failed read of a commit history counts toward the three failures in a row that stop a host; listing issue types in `discover` is a ticket of its own, and the README says where the Spike type's ID is found.

Three more, on 2026-11-29, after the review of ticket 02:

- **D128.** Turning `firstCommitEvidence` off does not remove at once what was stored while it was on. An issue's key, a pull request's key rows and its commit rows stay until the row is next written or until the next `backfill`, and a `backfill` with the setting off leaves none of them. Nothing reads them with the setting off, and no report, metric view or `query` result shows them. The README says this, and does not say that a store without the setting holds no key.
- **D129.** An offset that rounds to zero at one decimal is printed `0.0`, never `-0.0`. The before, equal and after counts are taken from the times themselves, so they still say which side the commit fell on.
- **D130.** A project key followed by a number written with a leading zero (`PAY-0012`) is not an issue key. It matches no issue and does not count as a second key beside another one. Jira never writes a key that way, so nothing is guessed.

Three more, on 2026-11-29, after the cross-ticket review of the foundation and ticket 07's report:

- **D131.** A row with no issue in it shows `0` in every count, also when a source was read in part: a count over no issues rests on no source. "Not known" (D125) is for a row that has issues and a count the store cannot give.
- **D132.** A commit history that the store held whole is removed when a later read of it fails, and the issue has no pair until a read succeeds. The pull request has changed, so the stored history may no longer be its history, and a first commit time is never given from a history that cannot be shown to be whole (D126).
- **D133.** The issues delivered between sprints are a second table in every sprint's report, headed as being of the whole store, with an offset line of their own. It is printed also when it has no issue.

Two more, on 2026-11-29, after the review of ticket 05:

- **D134.** When a read of a host stops after three failures in a row, a pull request the store already holds and whose commit history was refused in that read is still written with its commit state `failed`. The next read then treats it as failing as before, which does not count toward the three in a row, so repeated syncs get past pull requests whose commits cannot be read. The host's own state stays what a stopped read gives it.
- **D135.** On Azure DevOps the commits of an open pull request with a key are asked for at every sync, as its threads are, because the list gives no sign that a pull request has changed. A closed pull request whose history is stored costs nothing more. This is more than D122's "at the first read", and the owner accepts it.

Four more, on 2026-11-29, after the review of ticket 03:

- **D136.** An issue that Jira links to a pull request of a configured repository which the store does not hold has no first commit time and no offset, with the reason "missing history": the pull request that is not held may be the issue's first, and a later one cannot supply its time. A collected pull request of the issue may still show work observed by a date.
- **D137.** An issue's development links are read again when the issue's `updated` time has moved since they were read, and for every issue after a `backfill`. A link made without moving that time is seen at the next `backfill`, and the report and the README say that links are as of each issue's last change. Whether Jira moves `updated` when a pull request is linked is not documented; it is checked on the work laptop with `docs/runbooks/first-commit-jira-link-update-check.md`, and the rule is revisited if the answer is no.
- **D138.** An issue whose development links could not be read makes read in part only the rows of the sprint it was delivered in, or the between-sprints row, and not every sprint's rows.
- **D139.** After `firstCommitEvidence` is turned on over a filled store, a `sync` run before the `backfill` D123 asks for reads every issue's links, and the `backfill` reads them again. The extra pass is accepted; the README names the `backfill` as the first step.

One more, on 2026-11-29, after the merge of ticket 03:

- **D140.** A read of Jira's development links is a failed read of that source when three or more issues were asked about and none was answered: the command ends with an error at every such sync. With one or two issues asked about and none answered the read counts as finished, and those issues are stored as failed and make the rows read in part, so that one issue that can never be read does not fail every run.

Three more, on 2026-11-29, after ticket 06 was built:

- **D141.** The shape of Jira's answer for the commits of an issue is taken from an Atlassian knowledge base article that is marked Data Center only; no document gives it for Jira Cloud. That is accepted as enough to build on (D121). An answer in any other shape fails the read of that issue's commits and is never taken for "no commits". The real shape is checked on the work laptop before the commit candidates are relied on.
- **D142.** An issue's pull request links and its commit links from Jira are read and stored independently. An answer for commits that cannot be read costs the issue its commit candidates only: its pull request links are stored, and attribution by them goes on.
- **D143.** With commit histories read for every collected pull request (D122), Azure DevOps is asked for the commits of every open pull request at every sync, with or without a key. This widens D135 and is accepted: the threads of every open pull request are already asked for at every sync.

Two more, on 2026-11-29, after the review of ticket 06:

- **D144.** A commit Jira lists that is found in a stored pull request history is reported as found, in one pull request or in several, also when other histories were truncated or not read. Every sentence says what is known: found in the histories the store holds. Where the search was not complete, a line says that more pull requests may hold the commit, and no sentence says "exactly one" or "only".
- **D145.** D140's bound, and the stop after three failures in a row, are counted for each kind of Jira link on its own (D142). When three or more issues are asked for one kind and none is answered, that kind's read is a failed read and the command ends with an error at every such sync, while the other kind is read to the last issue and stored. If Jira Cloud's answer for commits has another shape than the article's (D141), that is every `sync` and `run` until the tool is corrected; `run` still derives and reports.

Two more, on 2026-11-29, after the review of ticket 08:

- **D146.** A route (the key in a branch name, the key in a title, a link in Jira) counts an issue it names whether or not the pull request is attributed to that issue. So the number of issues named by any route can be larger than the number with an attributed pull request: the difference is conflicting attribution and pull requests Jira lists that the store does not hold. The routes are counted per issue and never summed.
- **D147.** The reasons an issue has no first commit time are shown in nine columns: the eight reasons of the spec, with "no match" in two. "No match" counts an issue only where everything that could name it was read; "No match, search not complete" counts an issue for which nothing was found while something was not read, and is always a number, also in a row read in part, because it counts what the store knows it could not finish. A source that was not read is never shown as a search that found nothing.

## Testing Decisions

Use the existing in-process CLI pipeline as the acceptance seam: synthetic Jira and host responses, fixed clock, real collection and derivation, temporary SQLite store, sprint report and owner query. Test observable counts and timing rather than helper calls. Prior art: brief-visit treatment, incremental collection, owner query and PR timing pipeline scenarios.

- **Defining case:** A synthetic non-Spike issue is created Tuesday, first enters Development Thursday at noon for a brief visit, and is delivered Friday. Attributed PR A opens Tuesday with a Monday-noon author timestamp and is later abandoned. PR B opens Wednesday and merges before delivery. Expect one covered issue, evidence from both PRs, a **−72 hour** paired offset (same UTC offset), and a pre-creation flag. A later sync must neither double-count nor switch the start to B. Compare Jira-only measures before and after enabling evidence under both brief-visit treatments.
- Repeat with A’s history truncated: keep B’s evidence and the coverage denominator but report no paired offset. Exercise equal and unequal minima on tied openings, post-delivery opening with an older commit, and pre-delivery opening with a post-delivery author timestamp.
- Exercise both hosts, direct-only attribution, branch-only and title-only attribution, conflicts across routes, deleted branches, duplicate matches, key-prefix collisions, unique and multiple SHA-only candidates, and a source read failure distinct from a successful empty search.
- Verify ordinary starts still collect evidence; Spike drops from both numerator and denominator; between-sprint deliveries remain visible. Check a positive and a zero offset as well as a negative one. Verify through report and actual owner query that no issue key, PR number, SHA or per-issue timeline is shown, without real company data.

## Out of Scope

Changing Jira cycle time, replacing the brief-visit treatment, imputing starts, attributing individual effort, recalculating PR timing or proving whether Jira historically overwrote an ADO link. No requirement to inspect repositories outside the approved scope.

## Further Notes

The glossary and pilot plan record the owner’s attribution and eligibility decisions. Earlier research using a merged-by-delivery funnel established feasibility, not production coverage: open and abandoned attempts are eligible here. Recompute coverage under these rules before comparing results with the pilot. Implementation tickets and a runnable acceptance test are separate follow-up work.
