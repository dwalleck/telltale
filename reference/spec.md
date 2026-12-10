# Spec: Telltale as built — team delivery metrics from Jira and pull request hosts

Status: ready-for-agent

Written from the tool as implemented on 2026-12-09, not from the specs that led to it. It describes the tool's behavior as one specification, as though built in one pass. One thing is deliberately left out: the minimum group size, which withheld figures resting on few people. That rule was removed from the code on 2026-11-28 (ADR-0009). This spec has no such rule, no setting for it and no refusal of the old setting (see Out of Scope).

This spec comes with four companions, all in this folder:

- **[`GLOSSARY.md`](GLOSSARY.md).** Terms in **bold** on first use are defined there. Where this spec and the glossary differ on a definition, the glossary is the record.
- **The ADRs in [`adr/`](adr/).** They say why decisions were made.
- **[`CODING_STANDARDS.md`](CODING_STANDARDS.md).** The rules a review applies to a diff, each with the case that taught it.
- **[`research/jira-cloud-rest-api.md`](research/jira-cloud-rest-api.md).** The research behind the Jira Cloud facts under Host facts from research, with its sources. Its later sections replace earlier ones. Its `unverified` marks were written before the first run against a real site, which confirmed many of them.

On anything but a definition, where a companion and this spec differ, this spec is the record. Two such differences are known, both in the ADRs:

- The minimum group size that ADR-0003 (in its text as first written) and ADR-0008 describe is not built in any form.
- ADR-0009 says a configuration file that still has `minimumGroupSize` is refused with a message saying the setting was removed. The tool as implemented has that refusal, but this spec builds none: such a file is refused for an unknown setting, like any other (see Out of Scope, and Provenance under Further Notes).

The owner decisions (`D<n>`), tickets, notes and test names the companions cite are provenance only. Each passage states its rule itself.

## Problem Statement

The project owner, a senior .NET engineer, has to show leadership whether AI plan upgrades pay for themselves. Leadership thinks in spreadsheets and defaults to "time saved". Everyone on the team already uses AI, so "AI against no AI" cannot be measured. What can be measured is how the team's work flows, and whether structured AI use changes that. That means how long issues take, where they wait, and how long pull requests wait for review, approval and merge. The measurements have to be trustworthy and repeatable, start before the pilot so a baseline exists, and be defensible to a skeptical reader.

The data is scattered: issue history in Jira Cloud, pull requests in GitHub and Azure DevOps. None of these gives the needed figures. Jira's history is also misleading in a specific way. People often move an issue through several statuses at once after the work is done, so a status visit of a few seconds stands for days of real work. Those visits distort time in status and cycle time by an amount that differs from sprint to sprint.

The owner works on one Windows laptop managed by the organization, behind an intercepting TLS proxy. The organization's data may not leave the organization's systems. The team will only trust the measurements if no person is named in them. And because the success criteria must be fixed before results exist, every definition has to be explicit, dated and reproducible.

## Solution

`telltale` is a command-line tool that the owner runs in a **connected environment**. It collects the team's Jira board history and, optionally, the pull requests of listed GitHub and Azure DevOps repositories into one local SQLite store. Every person is replaced by a salted hash before anything is written. From that store it derives team-level flow metrics per sprint and writes two markdown files for each sprint:

- **The report:** delivered issues, **cycle time** by **point bucket**, **time in status**, baseline columns, pull request timing, the first commit evidence, a method note and a data quality footer.
- **The summary:** one table of medians and P85s against the baseline.

An ad hoc `query` command runs SQL over the metric views, and only over them.

The tool is built so that a figure means one thing:

- Durations are in **business days** in the team's time zone.
- Medians and P85s are computed the same way everywhere.
- A missing figure is never shown as zero.
- A figure built under one setting is never shown after the setting changes.
- Derived data is rebuilt from raw data at every derive, so a definition change is a rerun, never a migration.

Brief visits can be counted and, if the owner chooses, left out of time in status and cycle time. A second reading of when work started can be built from the first commit of an issue's first pull request. It sits beside Jira's start and never replaces it.

Day to day, the owner runs `telltale run`.

## User Stories

### Setting up

1. As the project owner, I want a `discover` command that reads my Jira site and board and writes the configuration file, so that I don't hunt for board, project, field and status IDs by hand.
2. As the project owner, I want `discover`'s first run to take the site address, the numeric board ID, the team's IANA time zone and the backfill start date, so that the file it writes is complete enough to run.
3. As the project owner, I want `discover` to find the Sprint and story point field IDs, and to let me name either by option when Jira lists none or several candidates, so that the collector asks for the right fields.
4. As the project owner, I want `discover` to list every status on the board in board order, each with a role proposed from its Jira category (`not started`, `work`, `blocked`, `done`), so that I can correct the mapping before any metric depends on it.
5. As the project owner, I want `discover` to list the site's resolutions but write the abandoned resolution list empty and never change it, so that only I decide which resolutions mean abandoned.
6. As the project owner, I want a rerun of `discover` to keep what the file already says and to save a backup before rewriting it, so that my corrections are never lost.
7. As the project owner, I want a status that is new to the board to be listed by a rerun for me to give a role, and no role written for it, so that the tool never guesses a role once I have set them.
8. As the project owner, I want `discover` never to write, change or remove `briefVisitThresholds` or `briefVisitTreatment`, so that settings I wrote by hand survive every rerun.
9. As the project owner, I want a rerun of `discover` on a file that `run` would refuse to write nothing and print "discover did not write <file>, because run would refuse it:" followed by `run`'s message, so that one rerun cannot overwrite a file I am still fixing.
10. As the project owner, I want `discover` to say plainly when Jira refuses its first call that the likely cause is the Jira email or API token, so that an authentication fault doesn't look like a bug.
11. As the project owner, I want any command to stop at once with a message about the proxy or the certificate when the very first request fails before Jira has answered anything, so that a TLS interception fault is named for what it is.
12. As the project owner, I want an authenticating proxy offered my signed-in user's credentials, so that the tool works behind a proxy that would otherwise answer 407 to every request.
13. As the project owner, I want the configuration file to hold no secrets and to allow comments and trailing commas, so that I can annotate it and review it safely.
14. As the project owner, I want a setting the tool does not know to be refused, so that a typo or a secret pasted into the wrong place is caught.
15. As the project owner, I want every refusal of the configuration to name the file and the setting and never to repeat text I typed in the file, so that a pasted secret is never echoed to the console.
16. As the project owner, I want a file that is not valid JSON to be refused with the line and the position of the fault and no text from the file, so that I can find the fault without exposing its content.
17. As the project owner, I want an ID written as a number where a string is expected (sprint and resolution IDs), the board ID written as a string, a sprint's name in place of its ID, a time zone abbreviation or offset, and any date form other than `yyyy-MM-dd` refused with a message that says what is allowed, so that common mistakes cannot quietly change a figure.
18. As the project owner, I want to list the organization's holidays one day per entry, so that a business day means the same thing in every figure.
19. As the project owner, I want to pin the baseline as a list of sprint IDs, so that the git history of the configuration shows the window was fixed before results existed.
20. As the project owner, I want a baseline sprint ID refused when the store holds no completed sprint with that ID, when the sprint started before the backfill start date the store was filled from, or when the sprint has no sprint window, so that a mistyped or incomplete baseline cannot quietly shrink or move.
21. As the project owner, I want a `secrets set` command for the Jira email, the Jira API token, the hashing salt, the GitHub token and the Azure DevOps token that stores each in Windows Credential Manager, so that no secret is ever in a file or the repository.
22. As the project owner, I want a secret's value asked for at a prompt that never shows it, or piped in with `--stdin`, and never taken as an argument, so that it doesn't land in shell history.
23. As the project owner, I want an empty value, or one with a control character such as a line break, refused with nothing stored, so that a bad paste never becomes a secret.
24. As the project owner, I want typing a secret refused where input does not come from a console, with a pointer to `--stdin`, so that a terminal that shows what is typed never shows a secret.
25. As the project owner, I want the rest of a paste of several lines read and thrown away, and the value refused, so that the lines after the first never reach the shell as commands.
26. As the project owner, I want `secrets set hashing-salt --generate` to store a new random salt, so that I don't have to invent one.
27. As a team member, I want a stored salt replaced only with `--replace`, with the refusal saying that the hashes already in the store would stop matching new ones, so that the store's pseudonyms are not broken by accident.
28. As the project owner, I want a salt that went missing to be restorable by typing it again, and `--generate` refused while the store holds people hashed under it, so that a lost salt is put back and not replaced by accident.
29. As a developer of the tool, I want secrets read from environment variables when not on Windows, so that I can build and try the tool on another machine.
30. As the project owner, I want no environment variable read for a secret on Windows, so that on the machine that holds real data every secret comes from Credential Manager.
31. As the project owner, I want each secret kept in Credential Manager for my Windows user on this machine only, never copied to other machines by a roaming profile, so that secrets don't travel.
32. As the project owner, I want a host's token asked for only when that host is configured, and neither host's token needed for the other, so that I set up only what I use.
33. As the project owner, I want a missing token to stop the command before it asks anything of any host, changing nothing in the store, so that a half-configured run leaves no half-written state.

### Collecting from Jira

34. As the project owner, I want a `backfill` command that fetches every issue in the board's projects updated on or after the backfill start date, plus the board's sprints, so that the baseline sprints are in the store.
35. As the project owner, I want `backfill` to replace the stored issues, changes and sprints in one transaction and print how many of each the store held before and holds now, so that I can see what changed.
36. As the project owner, I want `backfill` to refuse to replace a store holding issues or sprints with a fetch of none unless I pass `--allow-empty`, so that lost access or a wrong setting can't empty the store.
37. As the project owner, I want a `sync` command that fetches only what changed since the last sync or backfill, with an overlap wide enough for account time zones and search lag, so that routine runs take minutes and miss nothing.
38. As the project owner, I want reruns and missed runs of `sync` to be harmless, so that I can run the tool whenever the laptop is on.
39. As the project owner, I want a fetch from Jira to be stored whole or not at all, so that a command that fails on Jira has changed nothing.
40. As the project owner, I want `sync` to remove only an issue that has become an epic or a sub-task, and work deleted in Jira to stay until the next backfill, so that a sync never loses history by mistake.
41. As the project owner, I want the full history of status, the Sprint field and the story point field fetched for every issue, so that long histories are never cut short (ADR-0004).
42. As the project owner, I want epics, sub-tasks and types above epics left out of collection, so that containers and double-counted work don't distort the figures (ADR-0006).
43. As the project owner, I want statuses tracked by ID and kept as reference data that is only added and updated, so that a renamed status doesn't break history.
44. As the project owner, I want a change to the Jira site, board, projects, backfill start date, or the Sprint or story point field to make `sync` and the reading commands refuse and name the setting, saying to run `backfill`, so that the store never mixes data from two scopes.
45. As the project owner, I want a request that can fail on its own (408, 500, 502, 503, 504, a dropped connection after Jira has answered) retried up to five times, waiting as `Retry-After` asks or from 5 seconds doubling, so that a large backfill finishes unattended.
46. As the project owner, I want a rate-limited request (429) retried up to five times after the wait Jira asks for, counted apart from other failures, so that throttling and outages are handled separately.
47. As the project owner, I want each command to spend at most 15 minutes on failures per host it reads, and to end with "Run the command again later." when it stops at a limit, so that a failing network can't hold the laptop for hours.
48. As the project owner, I want only one command at a time to use the store, and a second to be told to wait for the first to finish, so that two runs never corrupt the store.
49. As the project owner, I want a reading command on a folder with no store to say "Run backfill first", so that the first step is obvious.

### Collecting pull requests from GitHub

50. As the project owner, I want an optional `github` setting that lists the repositories to read, and optionally the Ops team, the API address (for GitHub Enterprise Server) and a collect-from date, so that pull request timing covers exactly the repositories I choose.
51. As the project owner, I want each listed repository's pull requests read from the list most recently updated first, and the submitted reviews read only for a pull request that is new to the store or whose list entry changed, so that a later sync costs one request per changed pull request.
52. As the project owner, I want `sync` to stop reading a repository's list at the first page where nothing is new, and `backfill` to read it to the end, so that routine syncs are cheap and a backfill is complete.
53. As the project owner, I want the collect-from date to bound a pull request's last update, not its opening, so that a pull request opened long ago and merged recently is still read.
54. As the project owner, I want a stored pull request kept up to date after I move the collect-from date forward, and `backfill` needed to reach older ones after I move it back, so that moving the date never leaves stale rows.
55. As the project owner, I want a newly listed repository, or one listed again after being removed, read in full by the next sync, so that adding a repository never leaves half of it unread.
56. As the project owner, I want the pull requests of a repository taken off the list to stay in the store and count in no figure, so that I can add it back without a backfill.
57. As the project owner, I want the Ops team's members read at each sync, and each review classified once by the team as it is at the sync that first stores the review, so that no reviewer needs to be stored.
58. As the project owner, I want a sync that cannot read the Ops team (403, 404, or an answer that isn't a member list) to go on reading pull requests without reviews and say so on standard error, so that one permission gap doesn't block merge timing.
59. As the project owner, I want a single pull request whose reviews GitHub refuses or gives in a form the tool can't read stored without its reviews and asked for again at every sync, so that one bad pull request doesn't block the rest.
60. As the project owner, I want three such pull requests in a row to stop the read as a failed read of the host, without counting those already stored that way, so that a broken host is noticed and a known bad pull request doesn't trip it every time.
61. As the project owner, I want a read that stops part-way to keep every pull request it read whole, say how many, and record the host's last read as failed, so that a large first read can be finished over several runs.
62. As the project owner, I want GitHub's primary rate limit waited out when requests come back within five minutes, and otherwise the command to stop and name the time to run again, measured from GitHub's own clock plus five seconds, so that a clock running ahead doesn't end a wait early.
63. As the project owner, I want GitHub's secondary rate limit honored, waiting as `Retry-After` says and stopping when it asks for more than five minutes, and a 429 with no wait named retried after one minute then two, doubling up to five, so that the tool behaves well under throttling.
64. As the project owner, I want a 403 with requests left and no `Retry-After` treated as a refusal, not waited on, so that a permission problem fails fast.
65. As the project owner, I want GitHub's next page followed only on the host itself, and a link to anywhere else to stop the command, so that my token is never sent to another host.
66. As the project owner, I want the read that finds a stored pull request reopened to ask once for its issue events and keep only the closing and reopening times, so that a review made while it was closed is not taken for a review of it.
67. As the project owner, I want a pull request whose stored author hash was cleared by a backfill under a new salt to be asked for once, to learn its author before its reviews are read, so that the author's own review is never taken for a code review.
68. As the project owner, I want a change to `github.apiUrl` to make every command but `backfill` refuse, and the next `backfill` to remove the host's old rows, read it again from the new address and say how many it removed, so that the store never mixes two servers.

### Collecting pull requests from Azure DevOps

69. As the project owner, I want an optional `ado` setting with the organization, the repositories as `project/repository`, the automation identity IDs, an optional server address and an optional collect-from date, independent of `github`, so that I can read either host or both.
70. As the project owner, I want the whole pull request list read at every sync, the threads of every open pull request asked for at every run, and a completed or abandoned one asked for once after it closed, so that Azure DevOps' lack of an update time doesn't lose events.
71. As the project owner, I want the collect-from date to leave out pull requests closed before it and keep every open one whenever it was opened, so that old closed work isn't read.
72. As the project owner, I want a vote dated by the record of the vote itself and attributed to the reviewer that record names, and a reviewer's current vote never used, so that an Azure DevOps wait ends at a real, dated event.
73. As the project owner, I want the accounts in `automationIdentities` treated as automation whatever they write, classified once at first collection, so that a code scanner's votes never count as reviews.
74. As the project owner, I want the tool to ask for version 7.1 of the REST API and fail with a clear message on an older Azure DevOps Server, so that an unsupported server is named.
75. As the project owner, I want Azure DevOps' throttled answers (429) waited out as `Retry-After` says or from 5 seconds, and its 403 always taken as a refusal, so that GitHub's header meanings are never applied to another host.
76. As the project owner, I want a read that stops part-way to store what it read whole, given at least one pull request was read whole, so that repeated runs make progress.
77. As the project owner, I want a change to `ado.organization` or `ado.apiUrl` to be refused until a `backfill` removes the old rows and reads the new organization, so that two organizations are never mixed.

### Deriving

78. As the project owner, I want a `derive` command that drops and rebuilds every derived table and view from the stored raw data without calling any host, so that changing a definition or a setting means rerunning, never migrating (ADR-0002).
79. As the project owner, I want derive to be a pure function of the raw data, the settings and the as-of time, so that a completed sprint's report is identical each time it is generated from the same data.
80. As the project owner, I want the as-of time to be the clock moved just past the newest time any source reported, so that an event a host dates ahead of this machine's clock is still counted by the run that collected it.
81. As the project owner, I want a cycle to start at an issue's first entry into a `work` status, so that cycle time matches the settled definition.
82. As the project owner, I want `blocked` never to start a cycle, while time blocked after the start counts, so that waiting to start isn't counted as work and delay during work is.
83. As the project owner, I want a cycle to end at the last entry into a `done` status, with a move inside the done category (Done to Shipped) leaving the end unchanged, so that a release schedule the team doesn't control stays out of the figure.
84. As the project owner, I want a **reopen** recorded and the reopened issue's cycle to run to its final done, so that reopened work isn't shown as fast.
85. As the project owner, I want an issue closed with a resolution I listed as abandoned left out of the delivered count and cycle time, so that cancelled work doesn't look like throughput.
86. As the project owner, I want an issue in a done status whose history shows no move into done, or whose history ends in another status, counted as a changelog anomaly and not as **delivered**, so that inconsistent history never inflates throughput.
87. As the project owner, I want each delivery to belong to the sprint whose **sprint window** holds its delivery moment, and to the earliest-started sprint when windows overlap, so that every delivery is counted once.
88. As the project owner, I want a sprint window to run from the sprint's start to its completion (or to now while it runs), a closed sprint without a completion date to end at its planned end, and a closed sprint with neither to have no window and be reported as such, so that every sprint's window is explicit.
89. As the project owner, I want an issue delivered between sprint windows counted and reported as such, so that it isn't lost.
90. As the project owner, I want each delivered issue's point bucket taken from its story point estimate at the moment its cycle started, and issues with none grouped as unestimated, so that a re-estimate can't move it and unestimated work stays visible (ADR-0006).
91. As the project owner, I want **membership intervals** rebuilt from the Sprint field's history, and time in status clipped to both the sprint window and the issue's membership, so that a sprint is charged only for time the issue was in it.
92. As the project owner, I want time in status reported for statuses before done, counting an issue toward a status only when it spent more than zero business days there, so that empty passes don't inflate the counts.
93. As the project owner, I want every duration in business days (weekends and listed holidays left out, each day counted in full in the team's time zone) and in calendar days, so that our figures can be compared with other teams' (ADR-0001).
94. As the project owner, I want changelog entries deduplicated by history ID and ordered by time, then numeric history ID, so that a replayed or reordered history gives the same timeline.
95. As the project owner, I want inconsistent history (a move from a status the issue wasn't in, a change dated before the issue was created, a timeline that ends in a status other than the current one, a Sprint field that disagrees with its history) recorded as an anomaly without stopping derive, so that one bad issue never blocks a report.
96. As the project owner, I want derive to log the number of issues with anomalies and then each anomaly that is new since the last derive, and store the full list, so that I can investigate without the console flooding at every run.

### Brief visits

97. As the project owner, I want an optional `briefVisitThresholds` setting that gives a status a threshold in minutes, greater than zero and fractions allowed, so that I can say what the shortest believable stay in a status is.
98. As the project owner, I want a threshold refused when its status isn't in `statusRoles`, has the role `done`, or is listed twice, and refused when the threshold is not a number greater than zero or is too large or too small to be a length of time, with messages that quote no status ID and no threshold, so that a typo is caught without echoing the file.
99. As the project owner, I want a **brief visit** to be one unbroken stay that ended and lasted less than its status's threshold, measured in clock time over the issue's whole history, so that the rule is the same in every sprint.
100. As the project owner, I want a stay still in progress never to count as a visit, a stay of no length always to count as one, a stay exactly as long as the threshold not to count, and a stay bounded by a changelog anomaly never to count, so that the rule has no ambiguous cases.
101. As the project owner, I want each listed status that has a row in the sprint's time in status table to get one line at the end of the footer, giving how many issues in that row had a brief visit overlapping the time the sprint counts, so that I can see how much of a status's time may be board updates.
102. As the project owner, I want, when a listed status has the role `work`, a footer line giving how many of the sprint's delivered issues have a cycle that starts with a brief visit, so that I can judge how far cycle time is affected.
103. As the project owner, I want an optional `briefVisitTreatment` setting with the parts `timeInStatus` and `cycleTime`, each `count` or `exclude` and `count` by default, so that I decide per metric whether brief visits are left out.
104. As the project owner, I want `exclude` refused when no status is listed in `briefVisitThresholds`, and `exclude` for cycle time refused when no listed status has the role `work`, so that a treatment that would do nothing isn't accepted silently.
105. As the project owner, I want `exclude` for time in status to leave the time of every brief visit to a listed status out of the issue's time in that status before clipping, and an issue left with no business time to drop out of the row, so that the row describes the time that was really recorded.
106. As the project owner, I want `exclude` for cycle time to give a delivered issue whose cycle starts with a brief visit no cycle time, while it stays delivered and keeps its point bucket, so that a cycle that started at a board update doesn't distort its bucket.
107. As the project owner, I want a treatment to apply to every listed status and every sprint, the baseline sprints included, with no per-status treatment, so that sprint and baseline are measured alike.
108. As a leadership reader, I want a line under the heading that names the adjusted metrics, a mark on every adjusted time in status row, the number left out on each footer line, a note under the cycle time table, and a method note paragraph that says what was left out, why, and that leaving out is not a correction, so that I know exactly what the figures describe.
109. As the project owner, I want the brief visit counts and the count of brief-start cycles to be the same under either treatment, so that switching the treatment never changes what is counted.
110. As an analyst using `query`, I want a view that holds the treatment the derived data was built under, so that a figure read through `query` can be told from the same figure under the other treatment.

### Pull request timing

111. As the project owner, I want, for each sprint, the number, median and P85 of three **pull request waits**, each from first opening to the first code review, the first code approval and the merge, so that I can see where pull requests wait.
112. As the project owner, I want each wait counted once, at its full length, in the sprint window that holds the event that ended it, so that a pull request can count for its review in one sprint and its merge in a later one.
113. As the project owner, I want a wait whose ending event falls between sprint windows, or in more than one, counted in no sprint and its number given under the table, so that nothing is quietly dropped or double-counted.
114. As the project owner, I want each wait in elapsed days and in business days, with the median and P85 of each unit picked from that unit's ranking before any rounding, so that both readings are honest.
115. As the project owner, I want a pull request without the event to have no wait, and a sprint with no wait of a kind to show `none`, so that no wait is ever counted as zero.
116. As the project owner, I want a first code review on GitHub to be a submitted review (comment, request for changes or approval, even one dismissed later) by someone who is neither the author, a bot nor in the Ops team, made while the pull request was open, so that **time to first code review** measures human code review.
117. As the project owner, I want a first code approval to be the first approving review by such a person, independent of the first review, with an Ops approval kept as its own class, so that **time to first code approval** is not inflated by sign-off groups.
118. As the project owner, I want an approval collected before it was dismissed to stay an approval, and a pull request with a review already dismissed when first collected, before its first known approval, to have no approval figure, so that an approval that can't be relied on is never counted.
119. As the project owner, I want a review made during a closing whose end is known exactly not to end any wait, and a review between a closing and the collection that saw the reopening to count where the reopening's time isn't known, so that reopened pull requests are judged as fairly as the data allows.
120. As the project owner, I want the first code review and first code approval of a host left unstated in every sprint while its Ops team can't be read, with merge still shown, so that a review figure is never resting on unclassified reviews.
121. As the project owner, I want **Azure DevOps review events** (votes other than a reset, and text comments on a file, by someone who is neither author nor automation) to end the review wait, and votes in favour to end the approval wait, so that both hosts measure the same thing in their own terms.
122. As the project owner, I want an earlier vote whose voter or value can't be read to leave the pull request without the figure that vote could have ended, so that an uncertain first event is never replaced by a later one.
123. As the project owner, I want a second table of **pull requests without a first code review**, as of each sprint's close (or the run's as-of time for a running sprint), so that I can see which pull requests are behind the review figure and why.
124. As the project owner, I want each such pull request in exactly one group (waiting, closed without one, cannot be classified, history not read) and the first two split by what had been submitted (Ops only, automation only, no activity), so that the reasons are visible without adding any wait.
125. As the project owner, I want each configured host to have its own rows, and a combined row whose median and P85 are taken of the hosts' pooled waits, so that the combined figure is never an average of medians.
126. As the project owner, I want a pull request identified by host, repository and number, so that the same number on two hosts is two pull requests.
127. As the project owner, I want each row to say what it rests on: read, failed read, not read, reviews not read, repository not read, partial for a sprint before the collect-from date, and complete or partial for combined rows. Where the store holds nothing for such a row, the count should be `not known`, never 0, so that a missing host is never read as a host with no waits.
128. As the project owner, I want the report to be byte for byte what it is without pull requests when no host is configured, so that adding the feature changes nothing for a Jira-only deployment.
129. As the project owner, I want `run` to still derive and write the report when only a pull request host fails, marking that host's rows and then exiting with code 1, so that one host's outage doesn't cost me the sprint report.

### First commit evidence

130. As the project owner, I want an optional `firstCommitEvidence` setting, needing a pull request host, with a list of issue type IDs to leave out, so that I can add a second reading of when work started for issue types that involve code.
131. As the project owner, I want an issue's key kept with the setting and only with it, so that a store without the setting holds no issue key.
132. As the project owner, I want issue keys found in a pull request's source branch name and title, read in memory and keeping only the keys, by one matcher with exact rules (a configured project key, a hyphen, a number without a leading zero, boundaries on each side, any case), so that `feature/PAY-12-refunds` names PAY-12 and `REPAY-12`, `PAY-123` and `UTF-8` name nothing.
133. As the project owner, I want a pull request attributed to an issue when the keys found by every route together (branch, title, and Jira's link to it) are that one key, and to neither issue when two keys are found, so that a shared or mislabelled pull request is never given to the wrong issue.
134. As the project owner, I want Jira's development links (the pull requests and commits on an issue's Development panel) read in a step of their own after Jira's data is stored and before the hosts, so that the internal endpoint failing loses nothing else.
135. As the project owner, I want an issue's pull request links and commit links read and stored independently, so that a failure of one costs that one alone.
136. As the project owner, I want the read of links to count as failed when the client gives up, when three issues in a row are refused or not understood, or when three or more issues were asked and Jira answered none, counted for each kind on its own, so that a removed endpoint is noticed and one bad issue isn't.
137. As the project owner, I want what the store held of an issue's links kept when its answer is refused, not understood, or given up on, as long as the issue hasn't changed since, so that an unchanged issue keeps its attribution through a transient failure.
138. As the project owner, I want an issue asked about when it is new, has changed since its links were read, had a failed read, or is in the active sprint (at every sync), and every issue asked about at a backfill and after the repositories or a host's address change. Jira doesn't move an issue's update time when a link is added, and this rule still lets the active sprint's links be current.
139. As the project owner, I want a pull request address on a configured server that the tool can't read as a pull request to fail that issue's read rather than be guessed at, and a pull request outside the configured repositories kept only as "this issue has one", so that a configured repository's pull request is never mistaken for an outside one.
140. As the project owner, I want the commit history of every collected pull request read (on GitHub up to its 250-commit list; on Azure DevOps 100 per answer following the continuation token) and a history that can't be shown to be whole marked truncated, so that a first commit time is taken only from a whole history.
141. As the project owner, I want an issue's first pull request to be the earliest-opened attributed one opened by the delivery moment, whether it merged, closed or is still open, and its first commit time the earliest author time in its history, so that the **first attributed PR commit** follows the glossary exactly.
142. As the project owner, I want pull requests tied on the earliest opening to give a time only when every tied history is whole and gives the same earliest author time, and otherwise the issue flagged "first pull request ambiguous" with no choice made by number, so that a tie is never broken arbitrarily.
143. As the project owner, I want a first commit time before the issue was created kept and flagged, and one after the delivery kept, flagged and compared with nothing, so that inherited history and backports are visible without distorting the comparison.
144. As the project owner, I want an issue whose first history gives no time to be counted, where another of its pull requests opened by the delivery gives an earliest author time not after the delivery, as one whose work was observed by a known date, so that partial evidence is kept without being passed off as a first commit time.
145. As the project owner, I want a commit Jira lists for an issue looked for by its SHA in every collected history, and a pull request holding it called a candidate that attributes nothing, so that a shared commit is evidence of shared history, not of ownership.
146. As the project owner, I want "found in none" said only when everything that could hold the commit was read whole (the issue's commits as it is now, every stored history, every host with no collect-from date), and otherwise the search counted as not complete, so that absence is claimed only when it's known.
147. As the project owner, I want, for the delivered issues whose cycle starts with a brief visit, how many have an offset, the median offset in elapsed hours to one decimal, and how many first commit times are before, at and after the first entry into a work status, so that I can see whether the board's start was late.
148. As the project owner, I want each issue without a first commit time counted once under one of nine reasons: no match, no match with an incomplete search, outside scope, candidate only, conflicting attribution, opened after the delivery only, first pull request ambiguous, history missing, no usable date. That shows me why the evidence is missing.
149. As the project owner, I want the issues named by each route (key in branch, key in title, Jira link) and by any route counted, so that I can see how the team actually links work.
150. As the project owner, I want a table of what each source was for the sprint's rows (a host read, read from a start date, read in part, last read failed, not read yet; Jira's pull request and commit links held for every issue or not), so that a count of nothing is told apart from a source that wasn't read.
151. As the project owner, I want every number of the section that the store can't give to read `not known` while a source behind its row is incomplete, except in a row with no issue, where every count is 0, so that no missing evidence is shown as zero.
152. As the project owner, I want a second table of the same numbers for the issues delivered between sprints in the whole store, so that those issues are accounted for.
153. As the project owner, I want derive to refuse while an issue in the store has no key under the setting, naming how many and saying to run backfill, and `report` and `query` to add "Before derive, run backfill" when they ask for a derive, so that turning the setting on over a filled store tells me the order of steps.
154. As the project owner, I want turning the setting off to remove nothing at once, the stored keys and commits to go as their rows are next written, and a backfill with the setting off to leave none, so that turning it off is safe and its data does not linger forever.

### Reporting

155. As the project owner, I want a `report` command that writes one sprint's report and its summary from the derived data, defaulting to the most recently completed sprint and taking `--sprint <id>`, so that I can produce the current sprint and every baseline sprint.
156. As the project owner, I want the report's title to give the sprint's name and dates, so that each file is self-describing.
157. As a leadership reader, I want the delivered issue count, so that I can see throughput.
158. As a leadership reader, I want the issue count, median and P85 of cycle time by point bucket, in business and calendar days, with baseline median and P85 columns, so that I can judge each bucket against the team's own history.
159. As a leadership reader, I want the time in status table in board order with the issue count, median and total business days, and a baseline median column, so that I can see where issues wait.
160. As a leadership reader, I want baseline columns only when a baseline is configured, pooled over every issue of the baseline sprints, and a baseline cell reading `none` when no baseline issue is in the row, so that the comparison is explicit.
161. As a leadership reader, I want a method note that explains business days, cycle time, median and P85, time in status and its total, the baseline, open intervals ending at the as-of time, that removed work stays until a backfill, and that no person is named, so that I can trust what the figures mean.
162. As the project owner, I want the footer to give the as-of time in the team's time zone, the number of issues with changelog anomalies and the number delivered between sprints, both of the whole store, so that I can judge data quality.
163. As a manager, I want a summary file beside each report with the sprint's name and one table: each `work` status in board order, then cycle time over all delivered issues, with median and P85 in business days and each figure's signed whole-percent difference from the baseline, so that I can read the numbers alone.
164. As a manager, I want a summary figure with no data, and a difference with no figure, no baseline or a baseline of 0, to read `none`, a difference that rounds to zero to read `0%`, and halves rounded away from zero, so that the summary is unambiguous.
165. As the project owner, I want the summary's status figures to be exactly the report's for the same sprint and treatment, so that the two files never disagree.
166. As the project owner, I want the report and the summary both rendered before either is written, each written to a temporary file and then put in place, and a file in the way that is read-only or locked to stop the command before either is written, so that I never get one file without the other.
167. As the project owner, I want `report` refused when no sprint has completed and none is named, when the named sprint is closed without an end, or when it started before the backfill start date the store was filled from, so that a report is never too low without a sign.
168. As the project owner, I want the report refused, and no file written, when a metric view gives a row without one of its figures, so that a missing figure is never printed as 0.
169. As the project owner, I want a `run` command that does `sync`, then `derive`, then `report`, writing no report when Jira can't be read, so that the per-sprint routine is one command.

### Querying

170. As an analyst, I want a `query` command that runs one `SELECT` over the metric views and prints the rows as a markdown table, with the SQL given as an argument or in a file with `--file` but not both, so that I can answer follow-up questions without new code.
171. As a team member, I want `query` to be able to read only the metric views, with every raw and internal derived table out of its reach, so that ad hoc SQL can't read hashes or issue IDs.
172. As a team member, I want no metric view to give a person's hash, an issue ID, an issue key, a pull request number or a SHA, so that nothing `query` prints can be tied to a person or a piece of work.

### Keeping figures honest

173. As the project owner, I want `report` and `query` to refuse with "Run derive first." when the derived data is older than the raw data, so that a figure is never stale.
174. As the project owner, I want `report` and `query` to refuse, naming the setting, when the time zone or holidays, status roles or abandoned resolutions, the baseline, the brief visit thresholds or treatment, the pull request repositories, or the first commit evidence setting changed since the derived data was built, so that a figure is never shown under a setting it wasn't built with.
175. As the project owner, I want `report` and `query` to refuse derived data built by another version of the tool (told apart by the text of its SQL scripts and the compiled code of its rules), so that an upgrade never mixes old and new definitions.
176. As the project owner, I want a hashing salt that differs from the one the store's people were hashed with to be refused, with advice to restore it or run backfill, so that one person never becomes two.
177. As the project owner, I want the store to be disposable and rebuildable from the sources, so that a lost or corrupt file costs one backfill.

### Privacy

178. As a team member, I want my Jira account ID, and my account ID as a pull request author, replaced by a salted hash before anything is written, with no table that maps a hash to a name, so that the store can't be used to look me up (ADR-0003, ADR-0009).
179. As a team member, I want each person's hash keyed by the salt, and the salt identified in the store only by a fingerprint made the same way that equals no person's hash, so that the store gives away no more about the salt than any hash in it does.
180. As a team member, I want no name, email, login, issue summary, description, comment, pull request title, branch name, address, commit message or committer stored, and nothing of who reviewed a pull request, so that the store holds no free text about my work.
181. As a team member, I want no report and no metric view to group a figure by person, so that the tool doesn't become individual surveillance.
182. As a team member, I want no message on either console stream to hold an issue key or a SHA, and a message about an issue's links to name only Jira's internal issue ID, so that logs can be shared.
183. As a team member, I want no failure message to quote a host's answer or one of its headers, so that issue and person data in an answer never reach either console stream.
184. As a team member, I want the documents to call results "pseudonymous", never "anonymous", so that nobody overstates the protection a small team gets.

### Developing and trying the tool

185. As a developer of the tool, I want the tests to run against fake hosts with no network and no secrets, so that the suite runs anywhere and never touches real data.
186. As a developer of the tool, I want a developer tool that fills a working folder with a synthetic store from the fake Jira, so that I can try a published executable's `derive`, `report` and `query` by hand.
187. As a developer of the tool, I want at most four tests per test project to run at once by default, adjustable by an environment variable, so that running the suite leaves the machine usable.
188. As a developer of the tool, I want SQL scripts kept LF without a byte-order mark and checked in CI, so that a checkout's line endings never change the derived data's identity.

## Implementation Decisions

### Platform and constraints

- .NET 11, C# 15, nullable enabled, warnings as errors. Union types and other C# 15 features are used where they make the code clearer.
- The CLI parser is System.CommandLine. The store is SQLite through Microsoft.Data.Sqlite, with Dapper behind the store layer. HTTP is plain `HttpClient` with no vendor SDK (ADR-0004), using the system proxy and trusting the executing system's root certificates, which include the root of any intercepting proxy on its network.
- The tool runs on one Windows laptop for now. The host is kept thin, so a later move to AWS is a new host, not a rewrite (ADR-0007).
- Files live under the folder the tool is run from: the configuration at `config/telltale.json`, the store at `data/telltale.db`, and reports at `reports/sprint-<id>.md` and `reports/sprint-<id>-summary.md`. Users should run the tool from a working folder outside the repository.

### Modules

- **Core**, with no dependencies, holds the domain model and every rule that decides a figure:
  - interval math, the business-day calendar, status timelines, sprint membership and time in status;
  - workflow roles, cycles, delivery, delivery sprints and point history;
  - brief visits and treatment;
  - pull request timing and review rules per host;
  - issue key matching and pull request address parsing;
  - issue attribution, first commit evidence and shared-commit candidates;
  - identity hashing;
  - settings validation, and the abstractions for secrets and storage.
- **Derivation** is a pure function `(raw data, settings, as-of time) -> derived data`. It holds no I/O.
- **Collectors** holds one folder per source: Jira (the issue collector, discovery, development links), GitHub and Azure DevOps. They share one HTTP client, which owns retries, throttling, failure budgets and the distinction between a refusal of the thing asked for and the client giving up.
  - A collector returns a batch and writes nothing.
  - A pull request collector implements one interface that the pipeline yields per configured host.
  - A read that stops part-way hands over what it read whole, carried in a dedicated exception.
- **Storage.Sqlite** holds the migrations for the raw tables, the derived scripts (dropped and rebuilt at every derive), the metric view scripts, upserts, watermarks, salt checks, the raw digest, the record of derived-data identity, and the query guard.
- **Reporting** renders the markdown report and the summary from the metric views only, and writes the pair of files atomically.
- **Pipeline** holds the steps (collect, derive, report, query) and every rule about when one may run: staleness, foreign settings, the salt, the fetched range, the order of checks, and the as-of time.
- **Cli** is the composition root and the only laptop-specific project. It holds the commands, the configuration file reader with its converters, the secret stores (Credential Manager, environment) and the store lock.
- A developer-only **SeedStore** tool fills a working folder by running the real `backfill` against the tests' fake Jira.

### Configuration

- The configuration is JSON with comments and trailing commas allowed. Unknown keys are refused at every level. A setting whose null or malformed value must be refused by name has its own converter. `discover` checks an existing file's copy of a setting through the same reader `run` uses.
- The top-level shape:
  - `jira`: `siteUrl`, `boardId` (number), `projectKeys`, `sprintFieldId`, `storyPointFieldId`, `backfillStart`.
  - `statusRoles` maps a status ID to `not started`, `work`, `blocked` or `done`, in board order, with at least one `done`.
  - `abandonedResolutionIds`, `timeZone` (IANA `Area/City`), `holidays`, and the optional `baselineSprintIds`.
  - The optional `briefVisitThresholds`, `briefVisitTreatment`, `github`, `ado` and `firstCommitEvidence`.
- When two refusals apply, `discover` and `run` may each name a different one: each checks in its own order and stops at the first. Every message is true of the file.
- A setting that changes a figure is recorded with the derived data. `report` and `query` compare the record with the current configuration and refuse with a message that names the setting. The recorded settings are:
  - the time zone and holidays;
  - status roles and abandoned resolutions;
  - the baseline;
  - the brief visit thresholds, compared as lengths of time, so `6` and `6.0` are the same;
  - the brief visit treatment;
  - the pull request repositories;
  - the first commit evidence setting.
- A setting that changes what is collected is recorded in the collector's watermark: the Jira site, board, projects, start date and history fields, and each host's source address. A change refuses every command but `backfill`.

### Secrets

- There is one secret-store interface with two implementations: Windows Credential Manager on Windows, and environment variables (`TELLTALE_JIRA_EMAIL`, `TELLTALE_JIRA_API_TOKEN`, `TELLTALE_HASHING_SALT`, `TELLTALE_GITHUB_TOKEN`, `TELLTALE_ADO_TOKEN`) elsewhere.
- The secret names are `jira-email`, `jira-api-token`, `hashing-salt`, `github-token` and `ado-token`. A session asks only for the tokens of configured hosts, and asks for them before any request is made.
- The store keeps a fingerprint of the salt the people were hashed with. A different salt is refused by every command that reads or writes people. `secrets set hashing-salt` replaces a stored salt only with `--replace` (see Handling sensitive data). A `backfill` under a new salt hashes every Jira person again and clears every stored pull request author hash.

### Handling sensitive data

- **Hashing.** A person's hash is HMAC-SHA256, keyed by the salt (as UTF-8), over the account ID (as UTF-8), written as 64 lower-case hexadecimal characters. The salt fingerprint is the same HMAC over a fixed text that holds spaces. No account ID holds a space, so the fingerprint equals no person's hash, and getting the salt back from it is as hard as from any hash in the store. The salt is compared with the fingerprint before anything is fetched, and again by the store for every batch it adds.
- **A generated salt** is 32 bytes (256 bits, the key size HMAC-SHA256 is built for) from a cryptographic random generator, stored as base64.
- **The salt in `secrets set`:**
  - A stored salt is replaced only with `--replace`. The refusal says that the hashes already in the store would stop matching new ones.
  - With no salt stored and people hashed in the store, `--generate` is refused and a typed value is accepted, because typing it is how the original is restored.
  - A stored salt that was read and is not usable text is overwritten when the store holds no hashed people. When it does, the command refuses. The message says how to restore the original (`--replace`, then type it), and that a new salt makes every person count twice until a backfill.
  - A read of the secret store that failed is reported as it is, because the salt may be there and good.
- **A missing salt at collection:** when the store holds hashed people, the message says to restore the original, or to set a new one and run `backfill`, and that every other command stops until that backfill. Otherwise it says how to set one, and offers `--generate` where `secrets set` can write.
- **Windows Credential Manager:**
  - Each secret is a generic credential of the signed-in user, with the user name `telltale`, kept on this machine and not copied by a roaming profile. The entries are `Telltale/JiraEmail`, `Telltale/JiraApiToken`, `Telltale/HashingSalt`, `Telltale/GitHubToken` and `Telltale/AdoToken`. The value is UTF-16 text.
  - A value longer than Windows' limit of 2,560 bytes (1,280 characters) is refused, and nothing is stored.
  - When Windows refuses a write with error 1312, the message names the policy that usually causes it: "Network access: Do not allow storage of passwords and credentials for network authentication".
  - On reading, a missing entry (error 1168) is a secret not set. A trailing NUL written by another tool is dropped. A value that is not text (an odd number of bytes, or a control character) is unusable, and the message says to set it again. Any other failure names the Windows error.
- **Environment variables** are read only off Windows. On Windows no environment variable is ever read for a secret. `secrets set` cannot write to them: off Windows it refuses and names the variable to set.
- **Entering a value:**
  - No option or argument takes a value, because a command line is kept in shell history and shown in process lists.
  - Typed: the prompt goes to standard error, so redirecting standard output does not hide it. Typing is refused where input does not come from a console, and the message points to `--stdin`. Keys that type nothing are ignored, and Backspace removes a character outside the basic plane whole. Control characters are kept, so that the value is refused rather than stored different from what was pasted.
  - A paste of several lines arrives as keys still waiting after Enter. They are read and thrown away, so that the shell never runs them, and the value is refused. Line endings alone just end a one-line paste.
  - Piped, with `--stdin`: refused when nothing is piped in. At most 16 KiB is read. The bytes are UTF-8, or UTF-16 with a byte-order mark, decoded by the tool and not through the console's code page. Input that cannot be decoded is refused without quoting its bytes.
  - A value is stored, and read, without surrounding white space.
  - `--generate` and `--replace` apply only to the salt, and `--generate` cannot be combined with `--stdin`.
- **Values in memory:** every buffer the tool fills with a secret's value is overwritten with zeros before it is released. That covers the typed characters (and every array they outgrew), the piped bytes, and the managed and unmanaged copies of a credential's value. The strings passed on afterwards are ordinary managed memory and are not wiped.
- **Credentials on the wire:**
  - Jira: Basic authentication with the email and the API token. GitHub: a Bearer token. Azure DevOps: Basic authentication with an empty user name and the token.
  - Each client sends its requests to its configured host's address. GitHub's `Link` to the next page is followed as given, but only on the host itself. One that leads anywhere else stops the command, because following it would send the token there.
  - An authenticating proxy is offered the signed-in user's credentials. Without them it answers 407 to every request.
- **Messages:**
  - A failure message names the request by its method and address. It never quotes the host's answer, which can hold issue or person data, or one of its headers.
  - Where an address holds host text that may not be printed, that part is shown as `<not shown>`, as with Azure DevOps' `continuationToken`.
  - An exception's own message that could quote input, such as a decoding error's, is not passed on.
  - A database error prints SQLite's message, which names the condition and never row data. An exception the tool does not expect is a bug, and keeps its stack trace.
- **Files:** the tool sets no permissions of its own on the configuration, the store or the reports. They have what the user account gives files in the working folder.

### Store

- **Raw tables** are never edited by derive. They are written by upsert on the source's own IDs, with one exception: `backfill` replaces Jira's issues, changes and sprints in one transaction. The raw tables hold:
  - from Jira: issues (ID, type, status, resolution, created, assignee hash, current story points, current Sprint field, and the key only under the first commit evidence), changes, sprints (with state, start, end, completion), statuses and the watermark;
  - salt: the salt fingerprint;
  - pull requests: the pull request rows (host, repository, number, opened, merged, closed, author hash, history and commit states), review events (time and class, with no actor), past closings with reopening times, issue keys found per route, commits (SHA and author time), and per-host source records (address, collect-from date, repositories read, whether issue keys were read, last read state);
  - Jira development links: per-issue read records for links and for commits, the pull request links, the commit links, and the links source state.
- Migrations are numbered and append-only. A merged migration is never edited.
- Every connection that can write turns on SQLite's `secure_delete`, so a deleted row is overwritten and stays in no free page of the file. This covers person hashes under an old salt, the rows of issues that left scope, and the issue keys and SHAs removed when the first commit evidence is turned off. The setting is per connection, so it is set on every one.
- A **raw digest** is taken over the raw data record. Derived data built from another digest is refused as stale. Bookkeeping that should not ask for a derive is kept out of the digest, such as the order in which failed issues are retried.
- **Derived tables** are dropped and rebuilt at every derive:
  - from Jira: anomalies, board statuses, status and membership intervals, sprint windows, issue cycles, per-issue and per-sprint time in status, brief visits, and duration samples and figures;
  - from pull requests: pull request measures, waits, wait figures, pull requests without review and host coverage;
  - for the first commit evidence: the first-commit issues, pull requests, candidates, routes and sources;
  - the run record, which holds the as-of time, the time zone and the recorded settings.
- **Business days, medians and P85s each have one implementation.** C# computes every per-issue and per-sprint duration into derived tables. One shared SQL sample table and one figures script compute every median (the middle value, or the mean of the two middle values) and every nearest-rank P85 with window functions. Every figure goes through those two scripts.
- **Derived data identity** is the text of every derived and view script plus the compiled code of the Core and Storage assemblies. Any change to either, even a comment, makes existing stores ask for one derive.
- **Metric views are the only read path.** The views:
  - Jira: `delivered_per_sprint`, `cycle_time_per_sprint_and_bucket`, `cycle_time_all_buckets_per_sprint`, `time_in_status_per_sprint` (with `p85_business_days` as its last column), `baseline_sprint`, `baseline_cycle_time_per_bucket`, `baseline_cycle_time_all_buckets`, `baseline_time_in_status` (also with `p85_business_days`), `board_work_status` and `data_quality`;
  - brief visits: `brief_visits_per_sprint` (with `left_out_issue_count`), `cycle_starts_with_brief_visit_per_sprint` and `brief_visit_treatment`;
  - pull requests: `pr_timing_per_sprint` and `pr_without_review_per_sprint`;
  - first commit evidence: `first_commit_evidence_per_sprint` and `first_commit_source_per_sprint`.
- **No view gives a person's hash, an issue ID, an issue key, a pull request number or a SHA.** A count of nothing is 0. A figure that cannot be known is `NULL`, and the report prints it as `not known`. A figure with no data, such as a median over no issues, is `NULL` and printed as `none`.
- A view built by a derived script is internal, and `query` cannot read it.

### Query guard

- `query` refuses before running when the store has no derived data, when the data was built by another version, or when a metric view is missing or unreadable. Each of these refusals is a "Run derive first." refusal.
- Every metric view named anywhere in the SQL text is copied into a temporary table. An SQLite authorizer then allows reads of those copies only. A view name contained in another view's name is copied too, so view names are chosen to avoid surprising matches.
- The SQL runs on a read-only connection, so no SQL it is given can write to the file.
- Output is a markdown table.

### Jira collection

- **Changed issues** are found by JQL `updated >= "<watermark>"`, with a 48-hour overlap, because JQL reads the time in the account's time zone and the search index can lag. Upserts make the overlap harmless.
- **Changelogs** come from the bulk changelog endpoint: up to 1,000 issues per request, the status, Sprint and story point fields, and a page token followed until it is null. Entries are grouped by numeric issue ID. Missing `fieldId` falls back to `field`. Timestamps with `+0000` offsets are parsed with an explicit format.
- **Sprints** come from the board's Agile API. Statuses and fields come from the platform API.
- **Cost:** a first backfill makes one search per page of issues, plus one changelog request per thousand issues per page of history. A sync fetches only issues updated since the watermark, minus the overlap.
- **Backfill:** it replaces issues, changes and sprints. Statuses are only added and updated.
- **A read that stops:** a Jira fetch is stored whole or not at all.
- **A changed setting:** a change to the site, board, projects, start date or history fields refuses every command but `backfill`.
- **People:** the assignee is stored as of the last sync, hashed. Assignee history is not collected. No view reads the assignee.

### Pull request collection (GitHub)

- **Cost:** one list request per page per repository. One reviews request per pull request that is new or whose list entry changed (merge, close or last update). With the first commit evidence on, one to three commit requests per such pull request. One Ops team request per sync. One issue events request per pull request found reopened. One single-pull-request request only to recover an author hash cleared by a backfill under a new salt. A first read is bounded by `collectFrom`.
- **Backfill:** reads every list to its end. Stored pull requests are updated and never removed, with one exception: after an API address change, `backfill` removes that host's rows and reports how many.
- **A read that stops:** pull requests read whole are stored. The message says of how many the reviews were read, and with the evidence on, of how many the commits. The host is recorded as a failed read. The next run reads the whole list and asks only for what it lacks.
  - A pull request whose commits are refused is one of the three failures in a row. If the read stops at such a pull request and the store already held it, it is stored as one whose commits could not be read, so the next sync doesn't count it again.
- **A changed setting:** a repository added is read in full by the next sync. Until then a derive marks the host `repository not read`. A repository removed keeps its rows, which count in no figure. Moving `collectFrom` forward keeps stored rows up to date. Moving it back needs a backfill to take effect. A changed `apiUrl` refuses until a backfill.
- **People:** an author is stored only as a hash, hashed inside the collector. No reviewer is stored. Each review event is stored once, at first collection, with three fields: its kind (review; on Azure DevOps, vote or file comment), its outcome (approved, changes requested, commented, dismissed or unknown), and the class of whoever made it (human, author, Ops, automation or unknown). Logins, titles, branch names and comment text are never stored.

### Pull request collection (Azure DevOps)

- **Cost:** the whole list of every repository at every run. Threads of every open pull request at every run, and of a closed one once after it closed. With the evidence on, commits of every pull request at its first read, again when it is completed, abandoned or reactivated, and at every sync while it is open.
- **Backfill:** as GitHub. A changed organization or address removes the host's rows at the next backfill.
- **A read that stops:** stores what was read whole, given at least one pull request was read whole. There is one exception, for the third pull request in a row whose commits were refused: it is stored with what was read of it, as one whose commits could not be read, so repeated runs get past it.
- **A changed setting:** as GitHub. A change to `automationIdentities` applies only to events collected afterwards.
- **People:** the author is a hash. For a vote or file comment the store keeps its time, its direction (for, against, comment) and its class. Identity IDs, comment text and file paths are not stored.
- The tool asks for REST API version 7.1.

### Jira development links (first commit evidence only)

- **Endpoint:** the internal Development panel endpoint (summary and detail), which Atlassian may change without notice. An answer in a shape the tool does not know fails that issue's read. It is never read as "no links".
- **Cost:** one summary request per issue asked about, plus one detail request per connected tool and per kind (pull requests, commits) that the summary lists. A backfill asks about every stored issue. Every sync asks about every issue of the active sprint, so between N and 3N requests for N issues with GitHub as the one connected tool. Issues whose read failed are asked again at every sync, with no bound.
- **Backfill:** marks every issue's rows as read before the backfill (or kept before the backfill), keeps the update time they were read at, asks about every issue again, and removes the rows of issues that are gone.
- **A read that stops:** a failure of one issue's read keeps what the store held, if the issue has not changed since. Otherwise the issue is stored without that kind. Failed and kept issues are asked about after the others, the one asked about longest ago first. Neither counts again toward three failures in a row.
- **A changed setting:** a change to the repositories or a host's address means every link is read again, and until then the pull request links are held for no issue.
- **People:** only the issue ID, the repository and number of a configured repository's pull request, and each commit SHA are kept. Of an outside pull request the tool keeps only that the issue has one. Titles, branches, author and reviewer names, commit messages and changed files that Jira sends are never read into the store.

### Host facts from research

The hosts' documentation gives most of what the collectors need. It does not give the facts below, or gives them ambiguously. They come from research and checks against real hosts, and the collectors and the fakes are built on them. The research companion gives the sources and the history of the Jira Cloud facts. Many of the Jira Cloud facts were confirmed on a real site in a connected environment. Two were not: how the site answers a 429 without `Retry-After`, and whether it ever sends an empty page with a token. The open assumptions about the other hosts are in Further Notes.

**Jira Cloud**

- Issues are found with `POST /rest/api/3/search/jql`. The older `/rest/api/3/search` has been removed. `fields` is always sent, because the default is the ID only. The JQL is bounded by project and ends `ORDER BY updated ASC, id ASC`. `sync` sends `updated >= "yyyy-MM-dd HH:mm"`: the watermark less 48 hours, in UTC. Jira reads that time at minute precision in the calling account's time zone. The search asks for 100 issues a page.
- The search and bulkfetch are paged by `nextPageToken`. They give no `total` and no `startAt`. A page with no token (absent or null) is the last. The search's `isLast`, when given, must agree with the token. A token given twice, or an empty page that still gives one, stops the run. An issue met on two pages is kept once, as last seen.
- Bulkfetch (`POST /rest/api/3/changelog/bulkfetch`) takes at most 1,000 issue IDs and 10 field IDs and is asked for 10,000 entries a page. Its `created` may be an ISO string or a number.
- Timestamps come with offsets in more than one style (`+0000` on the platform API, `+10:00` on sprints). One parser takes both, and no offset is assumed to be UTC.
- History items without `fieldId` occur in old history. They are read by `field` in only two forms: `field` "status" with `fieldtype` "jira", and `field` "Sprint" with `fieldtype` "custom". A status change's `from` and `to` must be digits or empty.
- `discover` finds the Sprint field in `GET /rest/api/3/field` by `schema.custom` `com.pyxis.greenhopper.jira:gh-sprint`, never by name. Story point candidates are fields of type `com.pyxis.greenhopper.jira:jsw-story-points`, and custom number fields named "Story Points" in any case. A site often has two.
- The board's sprints (`GET /rest/agile/1.0/board/{boardId}/sprint`) are paged with `startAt`. A page is the last when `isLast` is true; without `isLast`, when `startAt` plus the page's length reaches `total`; with neither, at the first empty page. The run stops at a page that starts somewhere other than where it was asked to, at an empty page that says more follow, at a page holding only sprints already given, and when `isLast` and `total` disagree.
- `Retry-After` comes as seconds or as an HTTP date. It is waited out for at least 1 second and at most 5 minutes. A longer or unreadable one ends the run.
- On .NET 11 a TCP reset surfaces as `HttpRequestError.Unknown` with an `IOException` inside, not as `ConnectionError`.

**Jira's Development panel (internal, undocumented)**

- Summary: `GET /rest/dev-status/latest/issue/summary?issueId=<numeric issue ID>`. Its `summary.pullrequest` and `summary.repository` each have `overall.count` and `byInstanceType`, an object keyed by connected tool name, each with a `count`. Each tool with a count above 0 is asked for detail. A count above 0 that names no tool is not understood.
- Detail: `GET /rest/dev-status/latest/issue/detail?issueId=<id>&applicationType=<tool>&dataType=pullrequest` gives `detail[].pullRequests[].url`. The same with `dataType=repository` gives `detail[].repositories[].commits[].id`. Only those fields are read.
- A commit's `id` must be a whole SHA (40 or 64 hexadecimal digits), compared in lower case. Its `displayId` is shortened and is not used.
- An answer whose `errors` (and, in a summary, `configErrors`) is not empty is not a whole list. It fails that issue's read of that kind.
- A tool name goes into an address, so it must be an identifier: ASCII letters, digits, `-`, `_` and `.`.
- The commit detail's shape is the one Atlassian's knowledge base shows for Data Center. None is documented for Jira Cloud (see Further Notes).

**Azure DevOps**

- A vote is recorded as a system thread among the pull request's threads. Its `properties.CodeReviewThreadType` is `VoteUpdate`. Each property is `{"$type": ..., "$value": ...}`, and a bare value is read too.
- `CodeReviewVoteResult` is the vote: above 0 in favour, below 0 against, and 0 a reset, which is no review. A value that cannot be read is kept as unknown.
- `CodeReviewVotedByIdentity` is a key into the thread's `identities` object, and the voter is that identity's `id`. The author of the thread's comment is whoever wrote the system note, and is never taken for the voter. A voter the thread does not name is not guessed.
- The vote's time is the thread's `publishedDate`.
- A text comment on a file is a comment whose `commentType` is `text`, in a thread whose `threadContext.filePath` is set. Its time is the comment's `publishedDate` and its actor the comment's `author.id`. A thread or comment with `isDeleted` true is skipped.
- A pull request's commits come 100 per answer. More is signalled by an `x-ms-continuationtoken` header, whose value is sent back as the `continuationToken` parameter. The token's form is undocumented, and it is never shown in a message.

### Derive rules

These are the rules beyond the user stories.

- **Status timeline:** a change whose from-status is not the current status, or that is dated before the issue was created (treated as made at creation), is an anomaly and still applied. The timeline is compared with the issue's current status, and the membership with its current Sprint field.
- **Brief visit counting per sprint:** the count is of issues that had business time in the status during the sprint before anything was left out, and that have a brief visit overlapping the time the sprint counts. A zero-length stay on the instant counted time starts overlaps it. One on the instant it ends does not.
- **Cycle starts with a brief visit:** the stay that begins at the cycle's start, in the first work status entered or the status the issue was created in, is a brief visit. A later brief visit changes nothing. Under `exclude` the start is never moved to a later entry.
- **Pull request sprint assignment:** an event in exactly one sprint window, start included and end excluded, belongs to that sprint. An event in none or in several belongs to no sprint. This differs from a delivery, which goes to the earliest-started overlapping sprint.
- **Pull request coverage per host and sprint:**
  - `read`, `failed read`, `not read`, `reviews not read` or `repository not read`;
  - `partial` in place of `read` for a sprint that began before the date the stored pull requests were collected under;
  - the rows with no sprint are `partial` whenever a start date exists;
  - combined rows are `complete` only when every host's row is `read`.
- **First commit evidence:** attribution, routes, first pull request selection, candidate lookups and reasons are decided in one pass per delivered issue, using its first work-status entry before any treatment.
  - `coverage` and `commit_link_coverage` come from the source view and from nowhere else.
  - Jira links that are not held for an issue make `partial` only the rows of the sprint the issue was delivered in, or the between-sprints rows.
  - A row with no issue has 0 in every count.

### Report layout

The report is assembled in this order:

1. The title: the sprint's name and dates.
2. Under `exclude`, the line naming the adjusted metrics.
3. The delivered count.
4. Cycle time by point bucket: bucket, issues with a cycle time, median and P85 in business and calendar days, and the baseline median and P85.
5. Time in status: status, issues, median, total, and the baseline median. Rows are marked adjusted under `exclude`.
6. With a host configured, pull request timing: a Host column when there are several hosts, the waits counted in no sprint, and notes for measures not shown, hosts not read, repositories not read and collection from a start date. Then the "Without a first code review" table.
7. With the evidence on, the First commit evidence section, in this order:
   - the sprint table and the between-sprints table, followed by the offset lines;
   - the coverage note;
   - the candidate tables;
   - the reasons tables;
   - the route tables;
   - "What was read".
8. The method note.
9. The footer: the as-of time, anomaly issues in the whole store, issues delivered between sprints in the whole store, and the brief visit lines.

Further rules:

- Durations are rounded to one decimal only at rendering. Offsets round half away from zero.
- Tables are named in notes by their position. Adding a table before the last renumbers sentences in the report and in its tests.

### Command behavior

- `discover`, `backfill`, `sync` and `run` call Jira. `derive`, `report` and `query` call nothing.
- **`run`:** a Jira failure ends the run with no report. A failure of a pull request host or of Jira's development links is recorded, then the run derives and reports, and finally exits 1 with the failure's message. When both the links and a host fail, both messages are printed.
- **Collection order:** Jira's batch is stored first. Then the development links are read, then each host. One host's failure does not stop the others.
- **`derive`:** refuses with "No figures were derived." when it cannot build: a baseline sprint that is not completed, started before the fetched range or has no window; issue keys missing under the evidence setting; or an unparseable stored story point value.
- **Staleness:** every refusal whose remedy is to derive again is one exception type, which adds "Run derive first.". A refusal that also needs a backfill first catches that type and adds the backfill step.

## Testing Decisions

### What makes a good test

- It drives the tool the way the owner does, through a command. It asserts on what a person sees: the report and summary text (whole sections pinned where the wording is a decision), what `query` prints, both console streams, the exit code and which files were written.
- It asserts on stored rows only where the behavior is about what is stored: privacy, backfill replacement, rows kept through a failed read, and removal when a setting is turned off.
- It never asserts on private methods, internal derived tables that the behavior doesn't depend on, or the order of SQL statements.
- The numbers a test expects for a defining case are worked out by hand from the cases listed in its fixture's comment, never read off a run.
- A refusal is tested for its message, for its exit code and for leaving the store and the report folder unchanged.

### Seam 1: the command tree, in process (the main seam)

- One harness per test runs the real command tree in process with:
  - a temporary working folder with a real SQLite file;
  - an in-memory secret vault and a fake console input;
  - a fixed clock that the test moves;
  - fake hosts.
- **Fake hosts:** `FakeJira` (with discovery, sprints and development links), `FakeGitHub` and `FakeAdo` sit on one shared HTTP stub. A request with no route fails the test. Fakes answer with invented data in the hosts' shapes, never recorded responses. The shapes come from the vendors' documentation, and from Host facts where it says nothing. Where the documentation is ambiguous, a fake serves every variant: a last page with the token absent and with it null, and `created` as a string and as a number.
- **The clock:** a wait passes at once and moves the clock forward by the time waited, so retry, throttle and failure-budget rules are tested without sleeping. Code under test takes its timeouts from the injected clock.
- **Real transport failures** are a small set that use real sockets, for dropped, reset and refused connections and for timeouts.
- **Privacy scans:** each fake lists the invented personal and free text it serves. One scan runs a Jira-only scenario and searches every file written and both output streams for Jira's list. Each host's collection test scans for that host's list. A SHA and an issue key are searched for in the report and in `query` output, since they may legitimately be in the store.
- **One registry of metric views** is used by every test that speaks of all views. One test fails on a column whose name holds a word for a person.
- **Shared scenarios:**
  - the default workflow and sprints 41 and 42, with a half-hour gap between them so that a between-sprints event is easy to place;
  - first-commit scenarios for the defining case on each host;
  - one store with an issue for every reason and every route on both hosts.
- **With no host configured, the report stays byte for byte what it was.** Tests pin whole sections to hold this.
- Most behavior is tested here: commands and their refusals, collection rules per host (incremental sync, backfill replacement, reads that stop, throttling, reopenings, coverage), every figure and note of the report and summary, `query` and its guard, staleness, the salt and the store lock.

### Seam 2: the Core rules, directly

- This seam is used for definitions whose combinations would make command-level tests slow or unreadable: intervals, the business calendar, status timelines, sprint membership, time in status, brief visits and treatment, cycles, delivery and delivery sprints, point history, settings validation, issue key matching, pull request addresses, issue attribution, first commit selection, shared-commit candidates, pull request timing as-of rules, identity hashing.
- These tests call the rule's public entry point with invented histories, using a small shared workflow and time helpers.

### Conventions

- TUnit, not xUnit.
- At most four tests per project at once by default, set by `TELLTALE_TEST_PARALLELISM` (`0` for no limit; any other non-number stops the run).
- Report and query assertions normalize both actual and expected text to LF.
- SQL scripts are checked for LF, no byte-order mark and a final newline, in CI.
- Tests are checked by mutation: for each rule, a single find-and-replace in its source that breaks the rule must turn a named test red.

### Prior art

- None outside this spec: the build starts without a test suite. Seam 1 describes what most tests are built on: the harness, the fakes, the clock, the privacy scans, the metric view registry and the shared scenarios. Seam 2's tests share a small workflow and time helpers.

## Out of Scope

- **Any minimum group size, or any other withholding of a figure for the number of people or assignees behind it.** The tool has no such rule, no setting for it, no `suppressed` column and no view of team size. A figure resting on one person is shown like any other (ADR-0009). This spec also builds no refusal of a `minimumGroupSize` key: a file that has one is refused as an unknown setting, like any other unknown key.
- **Results grouped by person.** ADR-0009 allows them later as pseudonymous results, outside the sprint report and the Confluence page. None is built, and how a person label is made is a later spec.
- **Agent session collection and the structured versus ad hoc AI use comparison.** This covers the session exporter and importer, structured and ad hoc labels, ticket-branch sessions, seat value, and tokens or credits per merged PR. Grouping AI usage by person is undecided.
- **Review metrics beyond the three waits:** review rounds, not-fixed threads, reviewer wait against author wait, time to re-review, pull request size, reviews per active reviewer, and reviewer concentration.
- **The local git collector:** reverts and rework.
- **Linked bugs, the reopen rate as a reported figure, worklogs and hours per point.**
- **Confluence publishing, PNG charts, forecasting** (SLE, aging WIP, Monte Carlo) **and the replay benchmark.**
- **A DPAPI-protected secret file, scheduled-task setup and the AWS host.**
- **The footer count of issues re-estimated after their cycle started.** It has been proposed, and its definition still waits on the owner.
- **Checks against the real hosts in a connected environment.** These are manual checks, not tool behavior.
- **The two consented case studies.**

## Further Notes

- **Provenance.** The tool was built in five increments: the Jira flow report, brief status visits, brief visit treatment, pull request timing and the first commit evidence. The sprint summary and the removal of the minimum group size came after. This spec describes the result as one build, without the group-size rule and what existed only for it: the refusal of the removed setting, its documentation, and the guard that no view has a column for a withheld figure. The guard against a view column that names a person stays.
- **Definitions are dated records.** Metric definitions live in the glossary. Changing one is a commit with a reason, because the git history shows that criteria were set before results existed. The evaluation is judged with brief visits left out of both time in status and cycle time. The thresholds are the deployment's own configuration, held off the repository.
- **The first commit evidence is a second reading.** It changes no Jira figure and no success criterion. It rests on synthetic data until it has been checked against the real hosts.
- **Assumptions still open:** the Jira Cloud shape of the commit detail (`dataType=repository`), and whether Azure DevOps always fills an answer of 100 commits. On the second, the tool treats a final answer of exactly 100 commits with no continuation token as a possibly truncated history.
- **Upgrades.** A store built by any other version needs one `derive`, never a `backfill`, unless a message says otherwise.
- **Readiness.** This spec answers the five readiness questions (cost, backfill, a read that stops, a changed setting, people) for each source in Implementation Decisions.
