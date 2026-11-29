# Code map

Where a change goes, and what else it must touch. `system-design.md` says what each project is for; this file is the list of places that depend on each other without saying so. It names files, not lines.

## The flow

```
collect   src/Telltale.Collectors          Jira, then Jira's development links, then each configured pull request host
            -> raw tables                  src/Telltale.Storage.Sqlite/Sql/Migrations
derive    src/Telltale.Core/Derive         a pure function of the raw data, the settings and the as-of time
            -> derived tables              Sql/Derived   (dropped and rebuilt at every derive)
            -> metric views                Sql/Views     (the only thing `report` and `query` read)
report    src/Telltale.Reporting/SprintReport.cs
steps     src/Telltale.Pipeline/PipelineSteps.cs   what runs when, and the order of its checks
```

Most refusals are worded in `PipelineSteps.cs`, but not all. `SqliteStore` refuses derived data built by another version and a metric view it cannot read; `PipelineSession.StartAsync` refuses a missing store ("Run backfill first"); `ConfigFile` and `TelltaleSettings.From` refuse the configuration. A message changed in one place may have a copy in another. A refusal whose remedy is to derive again is thrown as `DeriveFirstException` (`UserFacingException.cs`), which adds the words "Run derive first.": `PipelineSteps.RequireCurrentDerivedDataAsync` finds such a refusal by that type when it has more to say.

## Tests

Most tests run the real command tree in process: `tests/Telltale.Pipeline.Tests/Harness/PipelineHarness.cs`, one per test.

- **Hosts** are fakes on one shared HTTP stub (`StubHttpHandler.cs`): `FakeJira`, `FakeGitHub`, `FakeAdo`. A request with no route fails the test.
- **The clock** is fixed and moved by the test (`SkippingClock.cs`). A wait passes at once and moves the clock forward by the time waited, so a timeout built on the injected clock (`CancelAfter`, `new CancellationTokenSource(timeout, clock)`) fires at once and shifts the as-of time. Code under test takes timeouts from real time.
- **`pipeline.QueryAsync`** reads any table directly. To test what the owner can see, run the `query` command (`HarnessSteps.QueryAsync`).
- **The default sprints** 41 and 42 have a half-hour gap between them; a pull request event placed there is in no sprint.
- **Privacy:** each fake lists the invented personal and free text it serves (`ForbiddenText`); new names, titles or logins go into that fake's list. `PrivacyScan.cs` runs a scenario with Jira only and searches every file and both output streams for `FakeJira`'s list and no other. The lists of `FakeGitHub` and `FakeAdo` are searched by each host's own collection test (`PullRequestCollectionTests`, `AdoPullRequestCollectionTests`). A new host fake needs the same scan in its collection test.

## Adding things

**A setting.**
`TelltaleConfig.cs` is the file's shape; each host has its own record (`GitHubConfig.cs`, `AdoConfig.cs`). `src/Telltale.Cli/ConfigFile.cs` reads the file and refuses an unknown key. A setting whose null or malformed value is refused by name has its own converter, registered in `ConfigFile.Options`, and `discover` checks an existing file's copy of it through `ConfigFile` too. `TelltaleSettings.From` checks the values.
A setting that changes a figure is recorded with the derived data, so `report` and `query` refuse figures built under the old value. That takes a field in `DerivedSource`, filled in `TelltaleSettings.Recorded` or `DerivedFrom`; a column in `Sql/Derived/run.sql`; the INSERT in `SqliteStore.ReplaceDerivedAsync` and the SELECT in `ReadDerivedSourceAsync`; and a check in `PipelineSteps.RequireCurrentDerivedDataAsync` whose message names the setting. Without the column, the stored record never equals the current one, and every report refuses with "Run derive first" however often derive runs.
A setting that changes what is collected needs an answer for a store already filled under the old value (`CODING_STANDARDS.md`).
Document it in the README under "Configuration file".

**A secret.**
`SecretName` in `ISecretStore.cs`, a row in `SecretInfo.cs`, a property and its `With...Token` method in `src/Telltale.Core/Secrets/CollectionSecrets.cs`, a line in `PipelineSession.StartAsync` that calls that method only when its host is configured, and a default in `PipelineHarness.Secrets`. The collector takes the token from `CollectionSecrets` in `PipelineSteps.PullRequestCollectors`. The README's `secrets set <...>` heading lists every secret's name.

**A raw table or column.**
A new file in `Sql/Migrations` with the next number. A merged migration is never edited.
The record goes into `RawData`: the raw digest is taken over it, and a fact outside it does not ask for a derive.
A person is stored only as `IdentityHash.Of(...)`, hashed inside the collector. A new hashed column joins the salt checks in `SqliteStore` and is cleared by a backfill under a new salt.

**A metric view.**
A file in `Sql/Views`. A view made by a `Sql/Derived` script is internal and `query` cannot read it.
Add its name to `tests/Telltale.Pipeline.Tests/Harness/MetricViews.cs`. One test fails on a column whose name holds a word for a person.
A view gives no person's hash and no issue ID, and no column says a figure was withheld: none is (ADR-0009). `NothingIsWithheldTests` fails on a column named for a person or for a withheld figure.
Describe the view in the README under `query`.
With no pull request host configured the report must stay byte for byte what it was: many tests pin whole sections.

**A SQL script of any kind** is LF, without a byte-order mark, with a final newline (`eng/check-sql-line-endings.ps1`). The derived data is identified by the text of the Derived and Views scripts and by the compiled code of Telltale.Core and Telltale.Storage.Sqlite (`SqliteStore.DerivingCode`). Any edit to one of them, even a comment in that C#, makes existing stores ask for a derive.

**A pull request measure.**
A line in `PullRequestTiming.Measures`, an arm in `PullRequestTiming.EndOf`, a label in `SprintReport.PullRequestMeasureLabels`. The views and the report take whatever measures are listed.
A measure is a metric definition: its definition goes into `GLOSSARY.md` and `docs/context/pilot-plan.md`, in a commit that says why (CLAUDE.md).

**A pull request host.**
- a config record, with its entries in `TelltaleSettings.PullRequestRepositories` and `TelltaleSettings.PullRequestSources`. Without the second, `PipelineSteps.RequireConfiguredPullRequestSourcesAsync` never checks that the host's stored rows were read from the configured server or organization;
- its key in `PullRequestHosts` (`src/Telltale.Core/Storage/RawPullRequests.cs`);
- a secret (above), `CollectionSecrets` included;
- a collector implementing `IPullRequestCollector` (`PullRequestCollection.cs`), yielded from `PipelineSteps.PullRequestCollectors`;
- its review rules beside `GitHubReviewRules.cs`, entered in the two tables at the top of `PullRequestTiming.cs`;
- each `host_scope = '...'` in `Sql/Views` (`pr_without_review_per_sprint.sql` names `'ado'`);
- its name in `SprintReport.PullRequestHostLabels`, and a reading of the report's text that is said of one host only (GitHub's Ops group, for one);
- a fake in the harness, with its own privacy scan (see Tests).

A collector returns a batch and writes nothing. A read that stops part-way hands over what it read whole in a `PullRequestReadStoppedException`.
`HostClient` tells a refusal of the thing asked for from the client giving up (`HostGaveUpException`); only the first is one pull request's failure.

**The first-commit evidence** (`firstCommitEvidence`; GLOSSARY: First attributed PR commit). Everything of it runs only while the setting is there.
- the setting: `FirstCommitEvidenceConfig.cs`, checked in `TelltaleSettings.From`, recorded as `DerivedSource.FirstCommitEvidence` (`run.first_commit_evidence`);
- turning the setting off removes nothing at once (owner decision D128): stored keys and commits go when their row is next written, and a backfill with the setting off removes them all (`RawBatch.RemovesFirstCommitEvidence`, carried out in `SqliteStore.WriteRawAsync`). A new table of this evidence joins that statement;
- the issue key: `RawIssue.IssueKey`, kept by `JiraCollector` only with the setting; derive refuses a store in which an issue has none (`FirstCommitEvidence.RequireIssueKeys`), and a refusal of `report` or `query` whose remedy is derive adds the backfill then (`PipelineSteps.RequireCurrentDerivedDataAsync`, which catches `DeriveFirstException`: every refusal that says "Run derive first." is thrown as that type, here and in the store);
- what a key is: `src/Telltale.Core/Evidence/IssueKeyMatcher.cs`, the one matcher for every host and route;
- a route by which a key is found for a pull request: a value in `IssueKeyRoutes`, and rows of `RawPullRequestIssueKey` in the host's `PullRequestBatch.IssueKeys`. A host's collector reads the text in memory and stores only the keys: the source branch name and the title, on both hosts;
- Jira's development links: `Collectors/Jira/JiraDevelopmentLinkCollector.cs`, run by `PipelineSteps.CollectBesideJiraAsync` after Jira's batch and before the hosts, written by `SqliteStore.WriteDevelopmentLinksAsync`. The raw records are in `RawDevelopmentLinks.cs` (`jira_link_read`, `jira_pull_request_link`, `jira_commit_link`, `jira_link_source`). An issue's pull requests and its commits (the detail's `dataType=repository`) are two reads that share the summary request (owner decision D142): each has its own row for an issue (`jira_link_read`, `jira_commit_read`), its own state as a source (`jira_link_source.state` and `.commits`), keeps what it read whatever became of the other, and is judged by the same rules for itself (the `Kind` class in the collector; three failures in a row, and D140's bound, each counted per kind by owner decision D145). `RawIssueLinkRead.Attempt` and `RawIssueCommitRead.Attempt` order the issues of which a read failed and are kept out of the raw digest (`[JsonIgnore]`). A message of the collector names a kind only when it alone failed. The endpoint is internal to Atlassian, so no shape of it is documented: an answer that is not understood fails that issue's read and is never an issue without links. An issue is asked about while the store does not hold its links as it is now (`RawIssueLinkRead.IsCurrentFor`); `SqliteStore.WriteRawAsync` clears that for every issue at a backfill and removes the rows of an issue that is gone. Which pull request an address names is `Evidence/PullRequestAddresses.cs`, the one place that knows how a host writes a pull request's address; its `Scope` is what the stored links were matched against, and a read under another scope replaces them all. A host added later needs its address form there;
- a commit history: rows of `RawPullRequestCommit` in `PullRequestBatch.Commits`, and its state in `RawPullRequest.Commits` (`PullRequestCommitStates`). In `GitHubCollector` it is read in the loop that reads the reviews, and in `AdoCollector` in the loop that reads the threads, under the same failure rules, and neither read waits for the other to succeed. The store replaces the keys and the commits of every pull request a batch writes with the batch's, so a collector that writes a pull request without reading its commits again gives the stored ones back. Each collector says in one place whether a pull request's history is wanted (`historyWanted` in `GitHubCollector` and in `AdoCollector`): of every collected pull request while the evidence is on (owner decision D122), since a commit Jira lists is looked for in every history. A read that stops says of how many stored pull requests the reviews or threads were read and of how many the commits (`ReadBeforeThat` in each collector). A history that cannot be shown to be whole is `truncated` (owner decision D126): `GitHubCollector.MostCommitsListed`, and in `AdoCollector` a last answer as long as `CommitsPerAnswer` with no continuation token;
- a host whose collector looks at branch names and titles says so in `RawPullRequestHost.IssueKeysRead`; until it does, `FirstCommitEvidence.Sources` counts the host as read in part. `Sources` gives Jira's development links a row of their own after the hosts, and the commits Jira lists another after that (`jira commit links`), on which only the numbers of the search by SHA rest;
- which pull requests are an issue's, by which routes, and why an issue has none (conflicting attribution, a link outside the configured repositories, no match; and a link to a pull request the store does not hold, which leaves the issue without a first commit time): `Derive/IssueAttribution.cs`. Which one is the first, what a tie on the earliest opening gives, a first commit time after the delivery (kept, flagged, in no pair), the date by which work was observed when the first history gives no time, and why an issue has no first commit time: `Derive/FirstCommitEvidence.cs`, with the reasons in `FirstCommitReasons`. What a commit Jira lists for an issue establishes when a pull request's history holds it (a candidate, never an attribution), and what the search for it came to: `Derive/SharedCommitCandidates.cs`, with the outcomes in `CandidateLookups`; `FirstCommitEvidence.WithCandidatesOf` builds the issues, their pull requests and the candidate rows in one pass (`Of` gives the first two), so the counts on an issue and its rows are decided in one place; it gives the reason `candidate only`. An issue's row says whether its search was of everything (`candidate_search_whole`); a commit found by a search that was not is still found, and the view counts such issues (`more_candidates_possible_issue_count`) so that the report can say more pull requests may hold it (owner decision D144). A search that found nothing is complete only when the issue's commits are current, every stored history is `read` and every host is read whole with no start date, whichever sprint the issue was delivered in: a pull request of any age can hold the commit. `Derivation.Derive` hands over each delivered issue with its first work-status entry before any treatment;
- derived: `first_commit_issue`, `first_commit_pr`, `first_commit_candidate`, `first_commit_source`; the offsets' median goes through `duration_sample.sql` (measure `first commit offset`);
- the metric view `first_commit_evidence_per_sprint` and the report's `AppendFirstCommitEvidence`, which is written only when `DerivedSource.FirstCommitEvidenceBuilt`. The view's rows with no sprint (issues delivered between sprints, of the whole store) are the report's second table and second offset line: a column added to the view's rows is added to both tables, and a note that says "this sprint" is given the sprint's rows only. The report takes the number of issue types left out from `DerivedSource.IssueTypesLeftOutOfFirstCommitEvidence` and says that types are left out only when there are any. A row with no issue has 0 in every count (owner decision D131): the view's CTE `resting` decides it for every count column written with `v.complete`, and no note speaks of such rows. The five counts of the search by SHA are the report's third and fourth table, written at the end of the section by `AppendFirstCommitCandidates`; those five counts follow the rule for a count of nothing by `coverage` and `commit_link_coverage` together (`resting.candidates_complete`), where every count before them follows `coverage` alone, which leaves the commits' row out;
- tests: `Harness/FirstCommitScenarios.cs` (the setting, the defining case on GitHub and on Azure DevOps, an issue delivered between sprints, an issue of an excluded type, and the lines of the section that several test classes pin), `FakePullRequest.OnBranch`, `.Titled` and `.Commit`, `FakeGitHub.Shas`, and the same members on `FakeAdoPullRequest` and `FakeAdo`, which also serves a second repository (`AddOtherRepository`) and a host that gives no continuation token (`GivesNoTokenForMoreCommits`); and `Harness/FakeJira.DevelopmentLinks.cs` (`LinkPullRequest`, `LinkBranch`, `LinkRepository`, `LinkCommit`; an issue without links answers with counts of zero). A SHA and an issue key may be in `store.db` and nowhere else, so they are scanned for in the report and in what `query` prints, not in `ForbiddenText`.

## Rules that live in one place

- **Business days, medians, P85:** `BusinessCalendar.cs` and `Sql/Derived/duration_sample.sql` with `duration_figures.sql`. Every figure joins those two scripts.
- **Sprint windows:** `SprintWindows.cs`. An issue's delivery in overlapping sprints goes to the earliest-started (`DeliverySprints.cs`); a pull request event in overlapping sprints goes to none (`PullRequestTiming.SprintOf`).
- **The as-of time:** `PipelineSteps.AsOf`: the clock, moved just past the newest time any source reported.
- **Issue keys:** `IssueKeyMatcher.cs` says what a key is; `IssueAttribution.cs` says when the keys found for a pull request attribute it. A key, a pull request number and a SHA are in raw and derived tables only: no metric view or report holds one, and no message holds a key or a SHA. A message about a request that failed quotes the request, and with it the pull request's number, as the reviews' messages do.
- **People:** a person is `IdentityHash.Of(...)` in a raw table and nowhere else. No metric view reads a hash, and nothing is grouped by person (ADR-0009). There is no minimum group size; `ConfigFile` refuses a file that still has `minimumGroupSize` (`RemovedMinimumGroupSize.cs`).
- **Stored times:** `StoredTime.cs`, UTC text to the millisecond. A time from a host is cut to that before it is compared with a stored one.
