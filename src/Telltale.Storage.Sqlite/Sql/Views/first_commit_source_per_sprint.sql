-- What each source of the first-commit evidence was for each sprint's rows of first_commit_evidence_per_sprint
-- (GLOSSARY: First attributed PR commit; the spec's "Report": mark sources not read or failed). The view has
-- rows only when the rebuild was made with the firstCommitEvidence setting, since first_commit_source has
-- none without it: one row per source and sprint
-- that counts, and one more per source with no sprint (sprint_id is null) for the rows of the issues
-- delivered between sprint windows. source is a pull request host ('github', 'ado'), 'jira development
-- links' (the pull requests Jira lists for an issue) or 'jira commit links' (the commits it lists), and
-- source_position orders them: the hosts as they are configured, then the two of Jira.
--
-- state says what the sprint's rows rest on of the source.
--
-- For a pull request host it is what first_commit_source holds of the host, with its start date made a matter
-- of the sprint:
--   'read'              the host's last collection ended, went through every configured repository and
--                       looked at every listed pull request for issue keys, and no start date counts against
--                       the sprint's rows;
--   'from a start date' the same, but the host's pull requests are collected from a start date (collectFrom)
--                       and the sprint began before it, so a pull request last active before that date is
--                       not in the store (owner decision D124). The rows with no sprint are in this state
--                       whenever the host has a start date: no sprint that began after the date says that
--                       the pull requests of an issue delivered between sprints are all in the store;
--   'partial'           the host's last collection ended, and either a repository configured now was not one
--                       it went through, or it ran without the setting;
--   'failed read'       the host's last collection failed;
--   'not read'          the host is configured and no collection of it has ever ended or failed.
--
-- For the pull requests Jira lists, and for the commits it lists, each by its own reads (owner decision D142),
-- it rests on the issues in the sprint's rows and on nothing else (owner decision D138):
--   'read'    the store holds them, as the issue is now, for every issue in the sprint's rows
--             (first_commit_issue.links_not_held, .commits_not_held), whatever became of the last read;
--   'partial' for an issue in the sprint's rows they are not held as the issue is now: they could not be
--             read for it, or were not asked for since it was fetched or last changed, which is also so of an
--             issue that a read which stopped never came to, and of every issue while they were never read;
--             and the pull requests Jira lists are held for no issue while the configured repositories or a
--             host's address differ from those they were matched against (FirstCommitEvidence.WithCandidatesOf).
-- Such an issue makes read in part the rows of the sprint it was delivered in, or the rows with no sprint,
-- and those of no other sprint. So a failed read of what Jira lists does not by itself make any sprint's rows
-- read in part: a sprint whose issues are all held from an earlier read rests on them as before, and stays
-- as it is from one sync to the next while nothing of it changes. An issue that is in no row (one that is not
-- delivered, or of a type the setting leaves out) changes no sprint's state here.
--
-- source_state is what first_commit_source holds of the source over the whole store, the same in every row of
-- the source: 'read', 'partial', 'failed read' or 'not read'. For what Jira lists it says what the last read
-- came to ('failed read': it stopped part-way, or came to its end with those of none of the three or more
-- issues it asked about, owner decisions D140 and D145), which a report says beside what the sprint's rows
-- rest on (owner decision D121).
--
-- kept_issue_count is, for the pull requests Jira lists and for the commits it lists, how many issues in the
-- rows hold them only through a read that failed and kept what the store held, the issue not having changed
-- since (first_commit_issue.links_kept, .commits_kept; owner decisions D154 and D156). Such an issue is held,
-- and leaves state 'read', but what it holds was not read at its last read. It is 0 for a pull request host.
--
-- Only under 'read' in every row of a sprint but that of the commits is an issue without an attributed pull
-- request an issue the sources were searched for: first_commit_evidence_per_sprint.coverage is 'complete'
-- exactly then, and its commit_link_coverage is 'complete' exactly when the row of the commits is 'read'.
--
-- The view gives no start date, no person, and nothing of any one issue or pull request.
CREATE VIEW first_commit_source_per_sprint AS
WITH counted_in AS (
    SELECT s.sprint_id, s.started FROM sprint_window s
    UNION ALL
    SELECT CAST(NULL AS TEXT), CAST(NULL AS TEXT)
),
not_held AS (
    SELECT c.delivery_sprint_id AS sprint_id, MAX(e.links_not_held) AS links, MAX(e.commits_not_held) AS commits,
           SUM(e.links_kept) AS links_kept, SUM(e.commits_kept) AS commits_kept
    FROM first_commit_issue e
    JOIN issue_cycle c ON c.issue_id = e.issue_id
    GROUP BY c.delivery_sprint_id
)
SELECT w.sprint_id,
       s.source,
       s.position AS source_position,
       CASE
           WHEN s.source = 'jira development links' THEN CASE WHEN COALESCE(n.links, 0) = 1 THEN 'partial' ELSE 'read' END
           WHEN s.source = 'jira commit links' THEN CASE WHEN COALESCE(n.commits, 0) = 1 THEN 'partial' ELSE 'read' END
           WHEN s.state <> 'read' THEN s.state
           WHEN s.collect_from IS NOT NULL AND (w.sprint_id IS NULL OR w.started < s.collect_from) THEN 'from a start date'
           ELSE 'read'
       END AS state,
       s.state AS source_state,
       CASE s.source
           WHEN 'jira development links' THEN COALESCE(n.links_kept, 0)
           WHEN 'jira commit links' THEN COALESCE(n.commits_kept, 0)
           ELSE 0
       END AS kept_issue_count
FROM counted_in w
CROSS JOIN first_commit_source s
LEFT JOIN not_held n ON n.sprint_id IS w.sprint_id;
