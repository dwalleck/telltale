# 09: Keep what an unchanged issue held when Jira refuses its answer

**What to build:** When Jira refuses one issue's development-link answer, or answers it in a shape the tool does not read, keep what the store held for that issue if the issue has not changed in Jira since it was read, as owner decision D154 already does when the client gives up.

**Blocked by:** None. Tickets 02 to 08 and the fix pass after the final review are merged.

**Status:** ready-for-agent

## Why

The owner decided this on 2026-11-29 (D156), after the fix pass built D154 and reported that the same reasoning holds for a refused answer. It was left for after the merge because today's behaviour is never wrong: the issue's sprint is marked read in part, and the next read restores what was lost.

Example, on synthetic data: issue FAKE-2 is in sprint 41, and its only route is a Jira link to a stored pull request. Its first commit time gives sprint 41's report one pair, with a median of -72.0 hours. A `backfill` asks Jira about every issue again, although nothing in Jira changed. Jira answers FAKE-2's summary once with a server error. Today FAKE-2 is stored as failed and its link is deleted, so it loses its pull request and the pair leaves sprint 41's report until the next `sync`. Under D154, a give-up at the same issue keeps the link, because FAKE-2's links are still as of its last change (D137).

## Acceptance criteria

- [ ] For each kind of Jira link on its own (D142), an issue whose answer of that kind is refused or not understood keeps the links or commits of that kind the store held for it, when the issue has not changed in Jira since they were read. They count as held, and the issue's sprint's rows are not read in part for it.
- [ ] When the issue has changed since they were read, what was held is removed, as today (the reasoning of D132).
- [ ] Either way the issue is asked about again at the next read, in the order that keeps one failing issue from holding up the others, and the console says which issue's answer failed and, for each kind, what was kept or removed.
- [ ] D140, D145 and D153 do not change: an issue whose answer was refused or not understood still counts as asked and not answered for the bound, so an answer Jira gives in a shape the tool does not read still ends every sync with an error.
- [ ] A store filled by a build before D154, whose backfill cleared the links' update times, behaves as it does today.
- [ ] Tests that were red first: the example above over two syncs, with FAKE-2 unchanged and with FAKE-2 changed in Jira; the same for the commits kind; an answer in an unreadable shape for an unchanged issue. The README and the collector's messages are true on each path.
- [ ] A row a backfill marked `read before backfill` is never counted as held by `derive`: pin it (after a backfill that gave up at the first issue, the other issues' rows are read in part) with a mutation record. Today the behaviour is right and no test fails when it is broken (the merger of the final fix pass, 2026-11-29).
- [ ] On a store whose update times a backfill of an earlier build cleared, a removal at a give-up does not say "since the issue changed in Jira", since that is not known there.
- [ ] Tests use TUnit, and all fixtures are synthetic.
