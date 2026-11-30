---
id: final-m1
status: active
project: Pipeline
filter: '/*/*/(PullRequestCollectionTests|FirstCommitCollectionTests)/*'
file: src/Telltale.Collectors/Http/HostClient.cs
expectedMatches: 1
find: |-
  if (parts.Length < 2 || !parts.Skip(1).Any(part => part.Replace(" ", "", StringComparison.Ordinal) is "rel=\"next\"" or "rel=next"))
              {
                  continue;
              }
replace: |-
  if (parts.Length < 2 || !parts.Skip(1).Any(part => part.Replace(" ", "", StringComparison.Ordinal) is "rel=\"next\"" or "rel=next"))
              {
                  return null;
              }
---
# final-m1: a list read stops at the first link of GitHub's Link header that is not the next page's

Claim (final review, finding 6): GitHub's `Link` header names the previous page first from the second page on
(its REST documentation, "Using pagination in the REST API"), so the next page is found wherever it stands
among the links. Once the fake wrote the header as GitHub does, a read that took the first link that is not
`next` for the end of the list would stop every list of three pages or more at its second page: a list of
pull requests, and a commit history of 250 commits, which would then be stored as whole at 200. At the base
the fake wrote `next` first and no test failed under this mutation.
- Verified 2026-11-29 at f4fda7d: red, 6 failed of 37 (Pipeline, filter /*/*/(PullRequestCollectionTests|FirstCommitCollectionTests)/*); restored.
