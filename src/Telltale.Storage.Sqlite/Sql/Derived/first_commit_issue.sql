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
-- FirstCommitReasons ('no match in readable scope', 'post-delivery PR only', 'first PR ambiguous', 'missing
-- history', 'unusable date', and the words of the routes that are not built yet); reason is null otherwise.
-- commit_predates_creation is 1 when first_commit is before the issue was created: the time is kept as it is.
-- commit_after_delivery is 1 when first_commit is after the issue's delivery moment (at that very moment is
-- not after it): the time is kept as it is, as evidence, and is compared with nothing.
-- work_observed_by is the moment by which work on the issue is known to have existed, when its first pull
-- request gives no first commit time (reason is 'missing history' or 'unusable date'): the earliest of the
-- earliest author times (first_commit_pr.earliest_commit, which a history gives only when it was read whole and
-- every commit in it has an author time) of the issue's other pull requests opened by the delivery, when it is
-- not after the delivery. It never stands in for first_commit and gives no offset; it is null in every other case.
-- An issue for which Jira lists a pull request of a configured repository that the store does not hold has
-- reason 'missing history' too (owner decision D136): that pull request may be the first, and neither its opening nor its history
-- is known. No row of first_commit_pr is selected for such an issue, and each of its collected pull requests
-- opened by the delivery can give work_observed_by.
-- offset_days is first_commit minus first_work_entry in elapsed days (the difference divided by 24 hours),
-- negative when the commit is the earlier; null unless the issue has both, and null when first_commit is after
-- the delivery.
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
    offset_days                 REAL NULL
) STRICT;
