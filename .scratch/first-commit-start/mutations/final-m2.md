---
id: final-m2
status: active
project: Pipeline
filter: '/*/*/(PullRequestCollectionTests|FirstCommitCollectionTests)/*'
file: src/Telltale.Collectors/Http/HostClient.cs
expectedMatches: 1
find: |-
              throw new HostGaveUpException($"{_host} answered {call} with a next page that is not under the configured address, so it was not followed. Nothing was stored.");
          }

          return null;
replace: |-
              throw new HostGaveUpException($"{_host} answered {call} with a next page that is not under the configured address, so it was not followed. Nothing was stored.");
          }

          throw new HostGaveUpException("mutated: a Link header without a next page");
---
# final-m2: a Link header that names no next page is not the end of the list

Claim (final review, finding 6): GitHub's last page of a list of several carries a `Link` header with the
previous and the first page and no next one; that header ends the list. At the base the fake wrote no header
on a last page, so this line was reached by no test; the mutation proves it is reached now.
