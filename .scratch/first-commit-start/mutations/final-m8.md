---
id: final-m8
status: active
project: Pipeline
filter: '/*/*/DevelopmentLinkCollectionTests/*'
file: src/Telltale.Collectors/Jira/JiraDevelopmentLinkCollector.cs
expectedMatches: 1
find: |-
  bool FailedBefore(RawIssue issue) => pullRequests.FailedBefore(issue) || commits.FailedBefore(issue);
replace: |-
  bool FailedBefore(RawIssue issue) => knownLinks.GetValueOrDefault(issue.IssueId)?.State == LinkReadStates.Failed || knownCommits.GetValueOrDefault(issue.IssueId)?.State == LinkReadStates.Failed;
---
# final-m8: an issue whose links a read kept when the client gave up there is asked about before the others

Claim (owner decision D154): the issue a read stopped at when the client gave up is asked about again at the
next read, after the others, as an issue whose read failed is, also when what the store held of it was kept;
in the store's own order an issue that stops every read would keep those after it from being asked about.
`DevelopmentLinkCollectionTests.An_issue_whose_links_a_read_kept_when_the_client_gave_up_there_is_asked_about_after_the_others_at_the_next_read`
was written after the code and passed when first run, so this mutation is its proof.
- Verified 2026-11-29 at b4916f7: red, 1 failed of 42 (Pipeline, filter /*/*/DevelopmentLinkCollectionTests/*); restored.
- Re-pointed 2026-11-30 by follow-up ticket 09: a kept row now counts as one whose last read failed for each kind (`LastReadFailed`, used for the order and for the count of failures in a row alike), so the order is that of the two kinds; the mutation leaves kept rows out of the order alone, as before.
- Verified 2026-11-30 at 09d5bb5: red, 1 failed of 42 (Pipeline, filter /*/*/DevelopmentLinkCollectionTests/*); restored.
- Verified 2026-11-30 at 0d942cc: red, 1 failed of 42 (Pipeline, filter /*/*/DevelopmentLinkCollectionTests/*); restored.
- Verified 2026-11-30 at ad6f552: red, 1 failed of 42 (Pipeline, filter /*/*/DevelopmentLinkCollectionTests/*); restored.
- Verified 2026-11-30 at 7c70208: red, 1 failed of 42 (Pipeline, filter /*/*/DevelopmentLinkCollectionTests/*); restored.
- Verified 2026-11-30 at e9ee70f: red, 1 failed of 42 (Pipeline, filter /*/*/DevelopmentLinkCollectionTests/*); restored.
