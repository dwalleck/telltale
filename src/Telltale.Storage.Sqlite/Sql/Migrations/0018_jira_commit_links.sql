-- What the first-commit evidence keeps of the commits Jira lists among an issue's development links
-- (GLOSSARY: Issue; owner decisions D120 and D121; the spec's "Shared SHA"), and the order in which issues
-- whose links could not be read are asked about again. Both stay empty or at their default while the
-- firstCommitEvidence setting was never on.

-- A commit that Jira lists for an issue: the issue's ID and the commit's SHA, in lower case, and nothing
-- else. Not the repository Jira names for it, not its address, not its author time as Jira gives it, nothing
-- of who wrote it and no message. The SHA is looked for in the commit histories the store holds
-- (pull_request_commit): a pull request that holds it is a candidate for the issue, and is not thereby the
-- issue's. The commit need not be in any stored history. An issue's rows are replaced together whenever its
-- links are read, as its rows in jira_pull_request_link are. The SHA is in no metric view.
CREATE TABLE jira_commit_link (
    issue_id TEXT NOT NULL,
    sha      TEXT NOT NULL,
    PRIMARY KEY (issue_id, sha)
) STRICT;

-- The place of the issue's last read among all reads of an issue's links, counted upward from 1 by the
-- reads themselves; 0 for a row written before this column existed. The issues whose last read failed are
-- asked about in this order, the one asked longest ago first, so that an issue at which a read stops every
-- time is the last of them and cannot keep another from being asked about. It says nothing of the issue,
-- and no figure rests on it.
ALTER TABLE jira_link_read ADD COLUMN attempt INTEGER NOT NULL DEFAULT 0;
