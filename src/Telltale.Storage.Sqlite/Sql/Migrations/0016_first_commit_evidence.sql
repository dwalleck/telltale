-- What the first-commit evidence keeps of a pull request (GLOSSARY: First attributed PR commit; owner
-- decisions D117, D119, D120 and D122). All of it stays empty or at its default while the firstCommitEvidence
-- setting was never on. The issue key it is matched by is 0015's.
--
-- What the store holds of a pull request's commit history (PullRequestCommitStates): 'read', 'truncated' (the
-- host's list cannot be shown to be whole: D126), 'failed' (asked for and not given; asked for again at the
-- next sync) or 'not read' (never asked for). Rows written before this column existed were never asked.
ALTER TABLE pull_request ADD COLUMN commits TEXT NOT NULL DEFAULT 'not read';

-- Whether the last read of the host that ended looked at the branch name of every pull request it listed
-- for issue keys: 1 when it ran with the setting on. While it is 0 the stored pull requests may lack keys
-- their branches hold, and the next read with the setting on goes through every whole list.
ALTER TABLE pull_request_host ADD COLUMN issue_keys_read INTEGER NOT NULL DEFAULT 0;

-- The issue keys found for a pull request, by where each was found (D119): route is 'branch' for the source
-- branch name. This is all that is kept of a branch name, which is read in memory and never stored. issue_key
-- is the key in upper case, kept whether or not the store holds an issue with it. A pull request's rows are
-- replaced together whenever its row is written.
CREATE TABLE pull_request_issue_key (
    host       TEXT NOT NULL,
    repository TEXT NOT NULL,
    pr_number  INTEGER NOT NULL,
    route      TEXT NOT NULL,
    issue_key  TEXT NOT NULL,
    PRIMARY KEY (host, repository, pr_number, route, issue_key)
) STRICT;

-- One row per commit of a pull request whose commit history was read (D120): the commit's SHA and its author
-- time, and nothing else. Nothing of who wrote or committed it is kept in any form, and no message. authored
-- is when the change was written, never the committer time; null when the host gave the commit without one.
-- A pull request's rows are replaced together whenever its row is written. The SHA is in no metric view.
CREATE TABLE pull_request_commit (
    host       TEXT NOT NULL,
    repository TEXT NOT NULL,
    pr_number  INTEGER NOT NULL,
    sha        TEXT NOT NULL,
    authored   TEXT NULL,
    PRIMARY KEY (host, repository, pr_number, sha)
) STRICT;
