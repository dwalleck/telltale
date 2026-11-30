---
id: final-m4
status: active
project: Pipeline
filter: '/*/*/(PullRequestCollectionTests|AdoPullRequestCollectionTests|AdoPullRequestsWithoutReviewTests)/*'
file: src/Telltale.Collectors/Ado/AdoCollector.cs
expectedMatches: 1
find: |-
  var historyWanted = _issueKeys is not null;
replace: |-
  var historyWanted = true;
---
# final-m4: Azure DevOps is asked for pull requests' commits with the setting off

Claim (final review, finding 13; owner decision D117): as final-m3, for the fake Azure DevOps.
- Verified 2026-11-29 at 98020d7: red, 15 failed of 38 (Pipeline, filter /*/*/(PullRequestCollectionTests|AdoPullRequestCollectionTests|AdoPullRequestsWithoutReviewTests)/*); restored.
