# 09: Keep what an unchanged issue held when Jira refuses its answer

**What to build:** When Jira refuses one issue's development-link answer, or answers it in a shape the tool does not read, keep what the store held for that issue if the issue has not changed in Jira since it was read, as owner decision D154 already does when the client gives up.

**Blocked by:** None. Tickets 02 to 08 and the fix pass after the final review are merged.

**Status:** resolved

## Why

The owner decided this on 2026-11-29 (D156), after the fix pass built D154 and reported that the same reasoning holds for a refused answer. It was left for after the merge because today's behaviour is never wrong: the issue's sprint is marked read in part, and the next read restores what was lost.

Example, on synthetic data: issue FAKE-2 is in sprint 41, and its only route is a Jira link to a stored pull request. Its first commit time gives sprint 41's report one pair, with a median of -72.0 hours. A `backfill` asks Jira about every issue again, although nothing in Jira changed. Jira answers FAKE-2's summary once with a server error. Today FAKE-2 is stored as failed and its link is deleted, so it loses its pull request and the pair leaves sprint 41's report until the next `sync`. Under D154, a give-up at the same issue keeps the link, because FAKE-2's links are still as of its last change (D137).

## Acceptance criteria

- [x] For each kind of Jira link on its own (D142), an issue whose answer of that kind is refused or not understood keeps the links or commits of that kind the store held for it, when the issue has not changed in Jira since they were read. They count as held, and the issue's sprint's rows are not read in part for it.
- [x] When the issue has changed since they were read, what was held is removed, as today (the reasoning of D132).
- [x] Either way the issue is asked about again at the next read, in the order that keeps one failing issue from holding up the others, and the console says which issue's answer failed and, for each kind, what was kept or removed.
- [x] D140, D145 and D153 do not change: an issue whose answer was refused or not understood still counts as asked and not answered for the bound, so an answer Jira gives in a shape the tool does not read still ends every sync with an error.
- [x] A store filled by a build before D154, whose backfill cleared the links' update times, behaves as it does today.
- [x] Tests that were red first: the example above over two syncs, with FAKE-2 unchanged and with FAKE-2 changed in Jira; the same for the commits kind; an answer in an unreadable shape for an unchanged issue. The README and the collector's messages are true on each path.
- [x] A row a backfill marked `read before backfill` is never counted as held by `derive`: pin it (after a backfill that gave up at the first issue, the other issues' rows are read in part) with a mutation record. Today the behaviour is right and no test fails when it is broken (the merger of the final fix pass, 2026-11-29).
- [x] On a store whose update times a backfill of an earlier build cleared, a removal at a give-up does not say "since the issue changed in Jira", since that is not known there.
- [x] Tests use TUnit, and all fixtures are synthetic.

## Comments

### 2026-11-30 — Built

Built on branch `followups/fc-09-10`, cut from `main` at `cecc6d6`, together with ticket 10. This ticket's commits: `23fdb1f`, `09d5bb5`, `813fb75`; the fixes after the reviews: `ce2aa8c`, `c3583c8`, `8464386`, `21ade75`, `faa45ef`, `46ef66a`, `ad6f552`, `87ab4a0`, `55ff802`; D160 and D161: `79d40ee`, `bb08b77`. Full check at `928de80`: build with no warnings, Core 350 passed, Pipeline 1651 passed, format, line endings and SQL line endings pass.

**How each criterion was met**

- *Kept while unchanged, each kind on its own (D142, D156).* A refused or unreadable answer of a kind goes through the same keep-or-remove step as D154's give-up. While the issue has not changed in Jira since its last read, what the store held is written again as `kept`, which counts as held, so its sprint's rows are not read in part for it.
- *Removed when changed.* As before. On a store whose update times a backfill of an earlier build cleared, it is removed too, and the console says it is not known whether the issue changed.
- *Asked again, in an order that cannot hold the others up.* An issue whose last read failed or was kept is asked after the others. A backfill marks a kept row `kept before backfill`, so it stays after the others there too (D160). The console names the issue's internal ID on every failure line (D161), and says for each kind what was kept or removed.
- *D140, D145 and D153 unchanged.* A refused issue still counts as asked and not answered; three or more with no answer still make the read fail.
- *A `read before backfill` row is never held.* Pinned; records 09-m1 and 09-m2.
- *Tests.* `DevelopmentLinkRefusalTests`, each red first against the collector before this ticket, except the `read before backfill` pin, which records prove.

**A reading the owner decided (D162).** The ticket's example has Jira answer "once with a server error". A server error is retried, and when the retries run out it is a give-up, which D154 already covered. So a refusal here is a 403, a 404 or an answer in a shape the tool does not read, and the tests use a 403.

**Reviews.** The ticket review (medium) found 7 points, none high: 2, 3, 4, 6 and 7 were fixed; 1 (a backfill asked kept issues first and could stop before the rest) was decided as D160 and built; 5 (a line that named no issue) was decided as D161 and built. The review of ticket 10 found two guards of this ticket with no test (now pinned, records 09-m10 to 09-m12) and a "kept" line said of an issue that held nothing (fixed).

**Mutation records.** 09-m1 to 09-m20, all red. Re-pointed to the same behaviour: 03-m12, 03-m28, 06-m38, 06-m49, 06-m50, 09-m3, final-m8.

**Decisions:** D154, D156, D160, D161, D162.
