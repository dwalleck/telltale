---
id: final-m3
status: active
project: Pipeline
filter: '/*/*/(PullRequestCollectionTests|AdoPullRequestCollectionTests|AdoPullRequestsWithoutReviewTests)/*'
file: src/Telltale.Collectors/GitHub/GitHubCollector.cs
expectedMatches: 1
find: |-
  var historyWanted = _issueKeys is not null;
replace: |-
  var historyWanted = true;
---
# final-m3: GitHub is asked for pull requests' commits with the setting off

Claim (final review, finding 13; owner decision D117): with `firstCommitEvidence` off nothing more is asked of
any host. The fakes answer a pull request's commits only while the run has the setting, so a request for them
with the setting off has no route and fails the test, as a request for any endpoint did before the feature
gave the fakes these routes. At the tip the final review read, this mutation failed only the tests that count
requests.
- Verified 2026-11-29 at 98020d7: red, 12 failed of 38 (Pipeline, filter /*/*/(PullRequestCollectionTests|AdoPullRequestCollectionTests|AdoPullRequestsWithoutReviewTests)/*); restored.
