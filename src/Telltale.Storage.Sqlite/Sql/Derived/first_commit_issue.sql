-- The first-commit evidence of one delivered issue (GLOSSARY: First attributed PR commit; FirstCommitEvidence.cs):
-- one row per delivered issue whose type the firstCommitEvidence setting does not leave out, with or without
-- a pull request. No row when the setting is off. It stands beside issue_cycle and changes nothing in it.
-- first_work_entry is the issue's first entry into a work status as Jira recorded it, before any treatment of
-- brief visits: issue_cycle.cycle_start is null for a cycle the treatment leaves out, and this is not. It is
-- null when the issue never entered a work status.
-- attributed_pr_count is the number of pull requests attributed to the issue (first_commit_pr), and
-- opened_by_delivery_pr_count how many of them were opened by the delivery moment (at that moment counts).
-- first_commit is the first commit time: the earliest author time of the pull request opened first among
-- those, or the one earliest author time of several opened at that same moment when all their histories give
-- the same. It is null when the evidence gives none, and reason then says why, in one of the words of
-- FirstCommitReasons ('no match in readable scope', 'outside scope', 'candidate only', 'conflicting
-- attribution', 'post-delivery PR only', 'first PR ambiguous', 'missing history', 'unusable date'); reason is
-- null otherwise. 'candidate only' is an issue with no attributed pull request for which a pull request holds
-- a commit Jira lists (first_commit_candidate): a shared commit alone attributes nothing.
-- commit_predates_creation is 1 when first_commit is before the issue was created: the time is kept as it is.
-- commit_after_delivery is 1 when first_commit is after the issue's delivery moment (at that very moment is
-- not after it): the time is kept as it is, as evidence, and is compared with nothing.
-- work_observed_by is the moment by which work on the issue is known to have existed, when its first pull
-- request gives no first commit time (reason is 'missing history' or 'unusable date'): the earliest of the
-- earliest author times (first_commit_pr.earliest_commit, which a history gives only when it was read whole and
-- every commit in it has an author time) of the issue's other pull requests opened by the delivery, when it is
-- not after the delivery. It never stands in for first_commit and gives no offset; it is null in every other case.
-- An issue for which Jira lists, for it alone, a pull request of a configured repository that the store does
-- not hold has reason 'missing history' too (owner decisions D136 and D149; one listed for two issues or more
-- is attributed to none of them): that pull request may be the first, and neither its opening nor its history
-- is known. No row of first_commit_pr is selected for such an issue, and each of its collected pull requests
-- opened by the delivery can give work_observed_by.
-- offset_days is first_commit minus first_work_entry in elapsed days (the difference divided by 24 hours),
-- negative when the commit is the earlier; null unless the issue has both, and null when first_commit is after
-- the delivery.
-- linked_commit_count is the number of commits the store holds as listed by Jira among the issue's
-- development links (jira_commit_link). candidate_pr_count is how many pull requests hold one of them in
-- their commit history (first_commit_candidate), and corroborating_pr_count how many of those are attributed
-- to the issue by a key or a link as well: neither changes attributed_pr_count, first_commit or selected.
-- candidate_lookup says what the search for those commits came to, in one of the words of CandidateLookups:
--   'single candidate'    one of the commit histories the store holds has such a commit;
--   'multiple candidates' more than one of them has, and none is chosen over another;
--   'no candidate'        none does, the commits Jira lists for the issue are held as the issue is now,
--                         every configured host was read whole and has no start date, and the history of
--                         every stored pull request of a configured repository was read whole;
--   'incomplete'          none was found, and that does not say none holds one: a stored history could not be
--                         read, was not read or cannot be shown to be whole, or a host was not read whole or
--                         has a start date (a pull request of any age can hold the commit, whichever sprint
--                         the issue was delivered in), or the issue's commits are not held as it is now, so
--                         that it is not known which commits Jira lists for it.
-- It is null when the issue's commits are held as it is now and there are none.
-- candidate_search_whole is 1 when the search was of everything that could hold such a commit (the three
-- conditions of 'no candidate'), and 0 otherwise. With a candidate found and 0 here, more pull requests may
-- hold the commit than were found: 'single candidate' says that one was found, never that no other holds it.
-- links_not_held is 1 when the store does not hold the pull requests Jira lists for the issue as the issue is
-- now (jira_link_read): they could not be read for it, or were not asked for since it was fetched or last
-- changed. commits_not_held is the same of the commits Jira lists for it (jira_commit_read), which are a read
-- of their own (owner decision D142). Either makes read in part the rows of the sprint the issue was
-- delivered in, or the rows of the issues delivered between sprints, and no other sprint's (owner decision
-- D138): first_commit_source_per_sprint says so for each sprint.
-- links_kept is 1 when the pull requests Jira lists for the issue are held only through a read that failed and
-- kept what the store held, the issue not having changed since (jira_link_read.state 'kept'; owner decisions
-- D154 and D156): the numbers rest on them, but they were not read at the issue's last read. commits_kept is
-- the same of the commits Jira lists for it.
CREATE TABLE first_commit_issue (
    issue_id                    TEXT PRIMARY KEY,
    first_work_entry            TEXT NULL,
    attributed_pr_count         INTEGER NOT NULL,
    opened_by_delivery_pr_count INTEGER NOT NULL,
    first_commit                TEXT NULL,
    reason                      TEXT NULL,
    commit_predates_creation    INTEGER NOT NULL,
    commit_after_delivery       INTEGER NOT NULL,
    work_observed_by            TEXT NULL,
    offset_days                 REAL NULL,
    linked_commit_count         INTEGER NOT NULL,
    candidate_pr_count          INTEGER NOT NULL,
    corroborating_pr_count      INTEGER NOT NULL,
    candidate_lookup            TEXT NULL,
    candidate_search_whole      INTEGER NOT NULL,
    links_not_held              INTEGER NOT NULL,
    commits_not_held            INTEGER NOT NULL,
    links_kept                  INTEGER NOT NULL,
    commits_kept                INTEGER NOT NULL
) STRICT;
