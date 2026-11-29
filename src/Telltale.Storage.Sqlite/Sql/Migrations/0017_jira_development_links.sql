-- What the first-commit evidence keeps of an issue's development links in Jira (GLOSSARY: Issue; owner
-- decisions D119 and D121): the pull requests Jira lists for an issue. They are read from an endpoint
-- Atlassian treats as internal, only while the firstCommitEvidence setting is on, in a step of its own after
-- Jira's own data is stored. All three tables stay empty while the setting was never on.

-- What the last read of one issue's development links came to: one row per issue that was asked about.
-- state is 'read' (Jira answered, and the issue's rows in jira_pull_request_link are what it listed, however
-- few) or 'failed' (asked for and not given, or not understood; none of its links is stored, and they are
-- asked for again at the next sync). issue_updated is the issue's own update time when its links were read:
-- an issue that changed since is asked about again, and so is every issue after a backfill, which clears it.
-- outside_scope is 1 when Jira lists for the issue a pull request that is of no configured repository.
-- Nothing of such a pull request is kept: not its repository, not its number, not its address.
CREATE TABLE jira_link_read (
    issue_id      TEXT PRIMARY KEY,
    state         TEXT NOT NULL,
    issue_updated TEXT NULL,
    outside_scope INTEGER NOT NULL
) STRICT;

-- A pull request of a configured repository that Jira lists for an issue: the issue's ID and the pull
-- request's identity in the store (pull_request's host, repository and number). This is all that is kept of
-- a link: no title, no branch name, no address, and nothing of the people Jira names with it. The pull
-- request need not be in the store. A link to a branch, to a repository or to a commit is not a link to a
-- pull request, and has no row. An issue's rows are replaced together whenever its links are read.
CREATE TABLE jira_pull_request_link (
    issue_id   TEXT NOT NULL,
    host       TEXT NOT NULL,
    repository TEXT NOT NULL,
    pr_number  INTEGER NOT NULL,
    PRIMARY KEY (issue_id, host, repository, pr_number)
) STRICT;

-- What the last read of Jira's development links came to, in one row; no row while they were never read.
-- state is 'read' (the read came to its end) or 'failed' (it stopped; the rows of the issues it had read by
-- then are stored). scope is the configured pull request hosts and repositories the stored links were
-- matched against: under another scope a link to a repository that is configured now may have been taken
-- for one outside it, so the next read asks about every issue again.
CREATE TABLE jira_link_source (
    state TEXT NOT NULL,
    scope TEXT NOT NULL
) STRICT;
