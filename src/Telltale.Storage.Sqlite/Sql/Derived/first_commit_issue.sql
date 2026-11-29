-- The first-commit evidence of one delivered issue (GLOSSARY: First attributed PR commit; FirstCommitEvidence.cs):
-- one row per delivered issue whose type the firstCommitEvidence setting does not leave out, with or without
-- a pull request. No row when the setting is off. It stands beside issue_cycle and changes nothing in it.
-- first_work_entry is the issue's first entry into a work status as Jira recorded it, before any treatment of
-- brief visits: issue_cycle.cycle_start is null for a cycle the treatment leaves out, and this is not. It is
-- null when the issue never entered a work status.
-- attributed_pr_count is the number of pull requests attributed to the issue (first_commit_pr), and
-- opened_by_delivery_pr_count how many of them were opened by the delivery moment (at that moment counts).
-- first_commit is the first commit time: the earliest author time of the pull request opened first among
-- those. It is null when the evidence gives none, and reason then says why, in one of the words of
-- FirstCommitReasons ('no match in readable scope', 'post-delivery PR only', 'first PR ambiguous', 'missing
-- history', 'unusable date', and the words of the routes that are not built yet); reason is null otherwise.
-- commit_predates_creation is 1 when first_commit is before the issue was created: the time is kept as it is.
-- offset_days is first_commit minus first_work_entry in elapsed days (the difference divided by 24 hours),
-- negative when the commit is the earlier; null unless the issue has both.
CREATE TABLE first_commit_issue (
    issue_id                    TEXT PRIMARY KEY,
    first_work_entry            TEXT NULL,
    attributed_pr_count         INTEGER NOT NULL,
    opened_by_delivery_pr_count INTEGER NOT NULL,
    first_commit                TEXT NULL,
    reason                      TEXT NULL,
    commit_predates_creation    INTEGER NOT NULL,
    offset_days                 REAL NULL
) STRICT;
