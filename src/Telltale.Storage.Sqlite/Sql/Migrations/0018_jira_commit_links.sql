-- What the first-commit evidence keeps of the commits Jira lists among an issue's development links
-- (GLOSSARY: Issue; owner decisions D120, D121, D141 and D142; the spec's "Shared SHA"), and the order in
-- which issues whose links could not be read are asked about again. All of it stays empty or at its default
-- while the firstCommitEvidence setting was never on.

-- A commit that Jira lists for an issue: the issue's ID and the commit's SHA, in lower case, and nothing
-- else. Not the repository Jira names for it, not its address, not its author time as Jira gives it, nothing
-- of who wrote it and no message. The SHA is looked for in the commit histories the store holds
-- (pull_request_commit): a pull request that holds it is a candidate for the issue, and is not thereby the
-- issue's. The commit need not be in any stored history. An issue's rows are replaced together whenever its
-- commits are read. The SHA is in no metric view.
CREATE TABLE jira_commit_link (
    issue_id TEXT NOT NULL,
    sha      TEXT NOT NULL,
    PRIMARY KEY (issue_id, sha)
) STRICT;

-- What the last read of the commits Jira lists for one issue came to: one row per issue that was asked
-- about its commits. It is a read of its own beside the read of the issue's pull request links
-- (jira_link_read; owner decision D142): either can fail without the other, each keeps what it read, and
-- each is asked for again by its own state. state is 'read' (Jira answered, and the issue's rows in
-- jira_commit_link are what it listed, however few) or 'failed' (asked for and not given, or not understood;
-- none of its commits is stored, and they are asked for again at the next sync). issue_updated is the
-- issue's own update time when its commits were read: an issue that changed since is asked about again, and
-- so is every issue after a backfill, which clears it. attempt is as in jira_link_read, below.
CREATE TABLE jira_commit_read (
    issue_id      TEXT PRIMARY KEY,
    state         TEXT NOT NULL,
    issue_updated TEXT NULL,
    attempt       INTEGER NOT NULL
) STRICT;

-- The place of the issue's last read among all reads of an issue's links, counted upward from 1 by the
-- reads themselves; 0 for a row written before this column existed. An issue asked about both kinds at once
-- has one place for both. The issues of which a read failed are asked about in this order, the one asked
-- longest ago first, so that an issue at which a read stops every time is the last of them and cannot keep
-- another from being asked about. It says nothing of the issue, and no figure rests on it.
ALTER TABLE jira_link_read ADD COLUMN attempt INTEGER NOT NULL DEFAULT 0;

-- What the last read of the commits Jira lists came to, beside what the read of the pull request links came
-- to (state): 'read', 'failed', or 'not read' for a row written before commits were read at all.
ALTER TABLE jira_link_source ADD COLUMN commits TEXT NOT NULL DEFAULT 'not read';
