-- The pull requests that hold, in their commit history, a commit Jira lists among the development links of
-- an issue of first_commit_issue (SharedCommitCandidates.cs; GLOSSARY: Issue): the candidates. One row per
-- issue and pull request, however many such commits the pull request holds; a pull request can be a
-- candidate for several issues, as a release that gathers the work of many is. No row when the
-- firstCommitEvidence setting is off. The commit is looked for by its SHA alone, in the history of every
-- stored pull request of a configured repository, on every host and whatever its branch name and its title.
-- A candidate is not the issue's pull request for holding the commit: it has no row in first_commit_pr for
-- that, gives the issue no first commit time and is never selected. attributed is 1 when the pull request is
-- the issue's by a key or by a link of Jira's as well (it has a row in first_commit_pr for this issue): the
-- shared commit agrees with that, and the pull request is still counted once. Where it is 0 the pull request
-- is a candidate only.
-- The row carries no author and no SHA: nothing here is grouped or counted by person.
CREATE TABLE first_commit_candidate (
    issue_id   TEXT NOT NULL,
    host       TEXT NOT NULL,
    repository TEXT NOT NULL,
    pr_number  INTEGER NOT NULL,
    attributed INTEGER NOT NULL,
    PRIMARY KEY (issue_id, host, repository, pr_number)
) STRICT;
