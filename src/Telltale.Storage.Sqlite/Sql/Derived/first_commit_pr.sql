-- The pull requests attributed to the issues of first_commit_issue (IssueAttribution.cs), each with what it
-- gives as evidence: one row per pull request, whatever became of it (merged, closed without a merge, still
-- open, opened after the delivery). opened is its first opening. opened_after_delivery is 1 when that is
-- after the issue's delivery moment: such a pull request is kept and never selected. commits is what the
-- store holds of its commit history (pull_request.commits). earliest_commit is the earliest author time of
-- its commits; null unless the history was read whole and every commit has an author time. selected is 1 for
-- the issue's first pull request, the one opened first among those opened by the delivery: at most one row
-- of an issue, but for a tie. Of several opened at that same earliest moment every one is selected when all
-- their histories give the same earliest author time, and none otherwise: a tie is never broken.
-- key_in_branch, key_in_title and jira_link say by which routes the pull request names the issue, each 1 or
-- 0: its key in the source branch name, its key in the title, and a link to the pull request among the
-- issue's development links in Jira. At least one is 1, and routes that agree are still one row.
-- The row carries no author: nothing here is grouped or counted by person.
CREATE TABLE first_commit_pr (
    host                  TEXT NOT NULL,
    repository            TEXT NOT NULL,
    pr_number             INTEGER NOT NULL,
    issue_id              TEXT NOT NULL,
    opened                TEXT NOT NULL,
    opened_after_delivery INTEGER NOT NULL,
    commits               TEXT NOT NULL,
    earliest_commit       TEXT NULL,
    selected              INTEGER NOT NULL,
    key_in_branch         INTEGER NOT NULL,
    key_in_title          INTEGER NOT NULL,
    jira_link             INTEGER NOT NULL,
    PRIMARY KEY (host, repository, pr_number)
) STRICT;
