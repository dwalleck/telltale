---
id: final-m5
status: active
project: Pipeline
filter: '/*/*/(IncrementalSyncTests|PullRequestCollectionTests)/*'
file: src/Telltale.Pipeline/PipelineSteps.cs
expectedMatches: 1
find: |-
  if (_settings.PullRequestAddresses is not { } addresses)
replace: |-
  if ((_settings.PullRequestAddresses ?? new Telltale.Core.Evidence.PullRequestAddresses(_settings.GitHub, _settings.Ado)) is not { } addresses)
---
# final-m5: Jira's development links are read with the setting off

Claim (final review, finding 13; owner decisions D117 and D121): with `firstCommitEvidence` off the endpoint
behind Jira's Development panel is not asked. The fake Jira answers it only while the run has the setting, so
a read of the links with the setting off fails the test.
- Verified 2026-11-29 at 98020d7: red, 30 failed of 43 (Pipeline, filter /*/*/(IncrementalSyncTests|PullRequestCollectionTests)/*); restored.
