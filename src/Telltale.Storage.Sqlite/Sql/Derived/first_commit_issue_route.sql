-- The routes by which a pull request of a configured repository names an issue of first_commit_issue
-- (IssueAttribution.cs; the spec's "Report": distinct issues per route): one row per issue and route, however
-- many pull requests name the issue by it. No row when the firstCommitEvidence setting is off. route is one of:
--   'branch'    the issue's key is in the source branch name of a stored pull request;
--   'title'     the issue's key is in the title of a stored pull request;
--   'jira link' Jira lists a pull request of a configured repository among the issue's development links,
--               whether or not the store holds that pull request.
-- A route that names an issue does not attribute by itself, and counts the issue all the same (owner decision
-- D146). The pull request may hold another issue's key as
-- well, and is then attributed to neither (first_commit_issue.reason is 'conflicting attribution' when the
-- issue has no other); or it is one Jira lists that the store does not hold (reason 'missing history', owner
-- decision D136). So an issue with a row here can have attributed_pr_count 0, and an issue with an attributed
-- pull request always has a row here. A commit Jira lists is no route: it makes a candidate
-- (first_commit_candidate). The row carries no pull request and no person.
CREATE TABLE first_commit_issue_route (
    issue_id TEXT NOT NULL,
    route    TEXT NOT NULL,
    PRIMARY KEY (issue_id, route)
) STRICT;
