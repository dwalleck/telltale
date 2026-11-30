-- The first-commit evidence per sprint (GLOSSARY: First attributed PR commit; owner decisions D117 and D125):
-- how many of the delivered issues have a pull request, and how an issue's first commit time lies to its
-- first entry into a work status. It stands beside the Jira figures and changes none of them. The view has
-- rows only when the rebuild was made with the firstCommitEvidence setting (run.first_commit_evidence is not
-- 'off'); then there is one row per sprint that counts and population, and one more per population with no
-- sprint (sprint_id is null) for the issues delivered between sprint windows.
--
-- population says which issues the row is of, and population_position orders them:
--   'delivered'   every issue delivered in the sprint whose type the setting does not leave out;
--   'brief start' those of them whose cycle starts with a brief visit (issue_cycle.starts_with_brief_visit,
--                 the same whatever the treatment for cycle time). This row is there only when a status
--                 listed in briefVisitThresholds has the work role, as in cycle_starts_with_brief_visit_per_sprint.
--
-- issue_count is the number of issues in the population. It comes from Jira alone and is always a count.
-- attributed_issue_count is how many of them have at least one attributed pull request (a pull request of a
-- configured repository for which exactly one issue key was found, the issue's, in its source branch name,
-- in its title or through a link to it among an issue's development links in Jira); opened_by_delivery_issue_count
-- how many have one that was opened by the issue's delivery moment; first_commit_issue_count how many have a
-- first commit time: the earliest author time in the whole commit history of the pull request opened first
-- among those. commit_predates_creation_issue_count is how many of those times lie before the issue was
-- created, and commit_after_delivery_issue_count how many lie after the issue's delivery moment; such a time
-- is kept as it is, and one after the delivery is compared with nothing. work_observed_issue_count is how many
-- issues have no first commit time, because the commit history of the first pull request gives none, and have
-- another pull request opened by the delivery whose history gives an earliest author time (it was read whole,
-- and every commit in it has an author time) that is not after the delivery: work on such an issue existed by
-- a known moment, which is not its first commit time.
--
-- pair_count, median_offset_hours and the three counts after it are given for 'brief start' and are null for
-- every other population (owner decision D125). pair_count is the number of issues that have an offset
-- (first_commit_issue.offset_days): a first commit time set against a first entry into a work status. An issue
-- without either time has none, and neither is ever filled in from the other. An issue whose first commit
-- time is after its delivery has none either: that time is kept and compared with nothing, so the issue is in
-- no pair and in none of the three counts after it. median_offset_hours is the
-- median of first commit time minus that entry, in elapsed hours: negative when the commit is the earlier.
-- The entry is the one Jira recorded, also for an issue whose cycle time the treatment leaves out. The median
-- is duration_figures', picked as every median is.
--
-- commit_before_entry_count, commit_at_entry_count and commit_after_entry_count split the pairs by the side
-- of the entry the first commit time lies on: before it, at the very same moment, after it. Every pair is in
-- exactly one of them, so where all three are numbers they add up to pair_count: under 'complete', and in a
-- row with no issue. Under 'partial' a side with no pair in the store is null, as every count of nothing is
-- there, while pair_count is the number of pairs the store holds: a row with one pair before the entry has
-- pair_count 1 and the counts 1, null and null. They are taken from the offset as derive computed it from the
-- two times, before any rounding (owner decision D129): an offset of two minutes before the entry is a
-- commit before it, though a report prints the offset as 0.0.
--
-- coverage says what the counts up to here rest on: 'complete' when every source of that evidence is 'read'
-- for the row's sprint (first_commit_source_per_sprint: each pull request host, and Jira's development
-- links, which are the pull requests Jira lists), and 'partial' otherwise. That view makes a source a matter
-- of the sprint: a host whose pull requests are collected from a start date is not 'read' for a sprint that
-- began before it (owner decision D124; the row with no sprint is 'partial' whenever there is such a date),
-- and the pull requests Jira lists are not 'read' for the sprint in which an issue they are not held for was
-- delivered, and for that sprint alone (owner decision D138). Under 'complete' a count of nothing is 0. Under 'partial' a count other than issue_count is
-- null where the row has issues and the store holds nothing for the count: what a source that was not read
-- would add is not known, and is not zero. A row with no issue in it has 0 in every count, also under
-- 'partial': a count over no issues rests on no source (owner decision D131). The CTE resting says which of
-- the two a row is, once, for every count column: a column written with v.complete follows the rule.
--
-- The five counts after those are of the commits Jira lists among an issue's development links, each looked
-- for by its SHA in the commit history of every stored pull request of a configured repository
-- (first_commit_issue.candidate_lookup; GLOSSARY: Issue). A pull request that holds such a commit is a
-- candidate for the issue and is not thereby the issue's: it is in none of the counts before these.
-- single_candidate_issue_count is how many issues have such a commit in one of the histories the store
-- holds, and multiple_candidates_issue_count how many have one in more than one of them. Both say what was
-- found: more_candidates_possible_issue_count is how many of those issues were found by a search that was
-- not of everything (first_commit_issue.candidate_search_whole is 0), so that more pull requests may hold
-- the commit than were found. no_candidate_issue_count is how many have a
-- commit Jira lists that no pull request holds, after a search of everything that could hold it: the issue's
-- commits are held as it is now, every stored history was read whole, and every pull request host was read
-- whole and has no start date. A start date counts whichever sprint the row is of: a pull request of any age
-- can hold the commit (SharedCommitCandidates.cs decides all of it, for each issue).
-- candidate_lookup_incomplete_issue_count is how many issues the search could not be finished for: no pull
-- request was found, and a stored history was not read whole, or a host was not read whole or has a start
-- date, or the commits Jira lists for the issue are not held as it is now, so that it is not known which they
-- are. An issue is in at most one of the four, and
-- in none when its commits are held as it is now and there are none. candidate_corroborates_issue_count is how
-- many issues have a pull request attributed to them by a key or a link that holds such a commit as well:
-- the commit agrees with that route, and the pull request is one pull request in every count above.
--
-- commit_link_coverage says what those counts rest on beside coverage: 'complete' when the commits Jira
-- lists are held for every issue in the row's sprint (the row 'jira commit links' of
-- first_commit_source_per_sprint is 'read' for it; owner decision D138 holds for the commits as for the
-- pull requests), and 'partial' otherwise. The commits are a read of their own (owner decision D142): it can have failed while
-- the pull request links were read, and then coverage and every count before these are as they are without
-- any commit. Those counts follow the rule for a count of nothing (null where the row has issues, 0 in a
-- row with none) when either coverage or commit_link_coverage is 'partial'; the counts before them follow
-- it by coverage alone.
--
-- The ten counts after those say why an issue has no first commit time (first_commit_issue.reason; the
-- spec's "Report"). no_first_commit_issue_count is how many issues have none, and each of them is in exactly
-- one of the nine after it: one for each reason, with 'no match in readable scope' divided in two (owner
-- decision D147).
-- no_match_issue_count is how many such issues were searched for everywhere: the row's coverage is
-- 'complete', and the commits Jira lists for the issue are held and there are none, or every history that
-- could hold one was read whole (candidate_lookup is null or 'no candidate'). It is the one count that says
-- a search found nothing, and the member step decides it for each issue (searched_whole).
-- no_match_search_incomplete_issue_count is how many issues nothing was found for by a search that was not
-- of everything: a source of the row was not read whole, or the commits Jira lists for the issue are not
-- held, or one was looked for and the search was not complete. That is never a finding that the issue has
-- no pull request. It is a count the store can always give, so it is a number in every row, also in a row
-- read in part (owner decision D147).
-- outside_scope_issue_count, candidate_only_issue_count, conflicting_attribution_issue_count,
-- post_delivery_only_issue_count, ambiguous_first_pr_issue_count, missing_history_issue_count and
-- unusable_date_issue_count count the issues of the other seven reasons, by what the store holds. They
-- follow the rule for a count of nothing by coverage. no_match_issue_count and candidate_only_issue_count
-- rest on the commits Jira lists as well, but only on those of an issue that could still come under them, whose
-- commits are not held: for no match, one nothing was found for or one with a candidate only, whose candidate
-- may be gone with its commits as the issue is now; for a candidate only, one nothing was found for or one
-- with nothing but a pull request outside the configured repositories. An issue with a first commit time, or
-- with another reason, can come under neither whatever its commits are. So under 'complete' coverage the two are counts, 0 too, unless
-- the row has such an issue, and then a count of none is null; where no issue of the row is without a first
-- commit time every reason is 0 (owner decision D131: a count over no issues is 0). Under 'partial' coverage a
-- row with issues has null in no_match_issue_count, whatever the store holds.
-- commits_could_change_reason_issue_count is how many issues of the row could be under another of the first
-- four reasons with the commits Jira lists for them held: those under no match (searched whole or not),
-- outside scope or candidate only whose commits are not held. It is a count the store can always give, so it
-- is a number in every row; a report says that the first four reasons are by what the store holds only where
-- it is not 0.
--
-- The last four counts are of the routes by which a pull request of a configured repository names an issue
-- (first_commit_issue_route): key_in_branch_issue_count, key_in_title_issue_count and jira_link_issue_count
-- are how many issues each route names, and any_route_issue_count how many are named by at least one. The
-- routes overlap, so the last is counted for itself and is not the sum of the three. A route names an issue
-- whether or not the pull request is attributed to it (owner decision D146): any_route_issue_count is attributed_issue_count and,
-- beside it, the issues that only a pull request with another issue's key or one the store does not hold
-- names. They follow the rule for a count of nothing by coverage.
--
-- No count is withheld for the number of people behind it (ADR-0009). The view reads no person, and gives
-- no issue key, pull request number, commit SHA or time of any one issue.
CREATE VIEW first_commit_evidence_per_sprint AS
WITH counted_in AS (
    SELECT s.sprint_id, s.started FROM sprint_window s
    UNION ALL
    SELECT CAST(NULL AS TEXT), CAST(NULL AS TEXT)
),
population AS (
    SELECT 'delivered' AS population, 1 AS position
    UNION ALL
    SELECT 'brief start', 2
    WHERE EXISTS (
        SELECT 1
        FROM json_each((SELECT brief_visit_thresholds FROM run)) j
        JOIN board_status b ON b.status_id = CAST(j.key AS TEXT)
        WHERE b.is_work = 1
    )
),
covered AS (
    SELECT w.sprint_id,
           COALESCE(MIN(s.source = 'jira commit links' OR s.state = 'read'), 0) AS complete,
           COALESCE(MIN(s.source <> 'jira commit links' OR s.state = 'read'), 0) AS commits_complete
    FROM counted_in w
    LEFT JOIN first_commit_source_per_sprint s ON s.sprint_id IS w.sprint_id
    GROUP BY w.sprint_id
),
member AS (
    SELECT p.population, c.delivery_sprint_id AS sprint_id, e.attributed_pr_count, e.opened_by_delivery_pr_count, e.first_commit, e.commit_predates_creation,
           e.commit_after_delivery, e.work_observed_by, e.offset_days, e.corroborating_pr_count, e.candidate_lookup, e.candidate_search_whole,
           e.reason, e.commits_not_held,
           (d.complete = 1 AND (e.candidate_lookup IS NULL OR e.candidate_lookup = 'no candidate')) AS searched_whole,
           EXISTS (SELECT 1 FROM first_commit_issue_route r WHERE r.issue_id = e.issue_id AND r.route = 'branch')    AS key_in_branch,
           EXISTS (SELECT 1 FROM first_commit_issue_route r WHERE r.issue_id = e.issue_id AND r.route = 'title')     AS key_in_title,
           EXISTS (SELECT 1 FROM first_commit_issue_route r WHERE r.issue_id = e.issue_id AND r.route = 'jira link') AS jira_link,
           EXISTS (SELECT 1 FROM first_commit_issue_route r WHERE r.issue_id = e.issue_id)                           AS any_route
    FROM first_commit_issue e
    JOIN issue_cycle c ON c.issue_id = e.issue_id
    JOIN covered d ON d.sprint_id IS c.delivery_sprint_id
    JOIN population p ON p.population = 'delivered' OR c.starts_with_brief_visit = 1
),
counted AS (
    SELECT m.population,
           m.sprint_id,
           COUNT(*)                               AS issue_count,
           SUM(m.attributed_pr_count > 0)         AS attributed_issue_count,
           SUM(m.opened_by_delivery_pr_count > 0) AS opened_by_delivery_issue_count,
           SUM(m.first_commit IS NOT NULL)        AS first_commit_issue_count,
           SUM(m.commit_predates_creation)        AS commit_predates_creation_issue_count,
           SUM(m.commit_after_delivery)           AS commit_after_delivery_issue_count,
           SUM(m.work_observed_by IS NOT NULL)    AS work_observed_issue_count,
           SUM(m.offset_days < 0)                 AS commit_before_entry_count,
           SUM(m.offset_days = 0)                 AS commit_at_entry_count,
           SUM(m.offset_days > 0)                 AS commit_after_entry_count,
           SUM(COALESCE(m.candidate_lookup = 'single candidate', 0))    AS single_candidate_issue_count,
           SUM(COALESCE(m.candidate_lookup = 'multiple candidates', 0)) AS multiple_candidates_issue_count,
           SUM(COALESCE(m.candidate_lookup = 'no candidate', 0))        AS no_candidate_issue_count,
           SUM(COALESCE(m.candidate_lookup = 'incomplete', 0))          AS candidate_lookup_incomplete_issue_count,
           SUM(m.corroborating_pr_count > 0)                            AS candidate_corroborates_issue_count,
           SUM(COALESCE(m.candidate_lookup IN ('single candidate', 'multiple candidates') AND m.candidate_search_whole = 0, 0)) AS more_candidates_possible_issue_count,
           SUM(m.first_commit IS NULL)                                                            AS no_first_commit_issue_count,
           SUM(COALESCE(m.reason = 'no match in readable scope' AND m.searched_whole = 1, 0))     AS no_match_issue_count,
           SUM(COALESCE(m.reason = 'no match in readable scope' AND m.searched_whole = 0, 0))     AS no_match_search_incomplete_issue_count,
           SUM(COALESCE(m.reason = 'outside scope', 0))                                           AS outside_scope_issue_count,
           SUM(COALESCE(m.reason = 'candidate only', 0))                                          AS candidate_only_issue_count,
           SUM(COALESCE(m.reason = 'conflicting attribution', 0))                                 AS conflicting_attribution_issue_count,
           SUM(COALESCE(m.reason = 'post-delivery PR only', 0))                                   AS post_delivery_only_issue_count,
           SUM(COALESCE(m.reason = 'first PR ambiguous', 0))                                      AS ambiguous_first_pr_issue_count,
           SUM(COALESCE(m.reason = 'missing history', 0))                                         AS missing_history_issue_count,
           SUM(COALESCE(m.reason = 'unusable date', 0))                                           AS unusable_date_issue_count,
           SUM(COALESCE(m.reason IN ('no match in readable scope', 'candidate only') AND m.commits_not_held = 1, 0)) AS could_be_no_match,
           SUM(COALESCE(m.reason IN ('no match in readable scope', 'outside scope') AND m.commits_not_held = 1, 0)) AS could_be_candidate_only,
           SUM(COALESCE(m.reason IN ('no match in readable scope', 'outside scope', 'candidate only') AND m.commits_not_held = 1, 0)) AS commits_could_change_reason,
           SUM(m.key_in_branch)                                                                   AS key_in_branch_issue_count,
           SUM(m.key_in_title)                                                                    AS key_in_title_issue_count,
           SUM(m.jira_link)                                                                       AS jira_link_issue_count,
           SUM(m.any_route)                                                                       AS any_route_issue_count
    FROM member m
    GROUP BY m.population, m.sprint_id
),
resting AS (
    SELECT w.sprint_id,
           p.population,
           d.complete AS read_whole,
           d.commits_complete AS commits_read_whole,
           (d.complete = 1 OR NOT EXISTS (SELECT 1 FROM counted c WHERE c.sprint_id IS w.sprint_id AND c.population = p.population)) AS complete,
           ((d.complete = 1 AND d.commits_complete = 1) OR NOT EXISTS (SELECT 1 FROM counted c WHERE c.sprint_id IS w.sprint_id AND c.population = p.population)) AS candidates_complete
    FROM counted_in w
    CROSS JOIN population p
    JOIN covered d ON d.sprint_id IS w.sprint_id
)
SELECT w.sprint_id,
       p.population,
       p.position AS population_position,
       CASE WHEN v.read_whole = 1 THEN 'complete' ELSE 'partial' END AS coverage,
       COALESCE(c.issue_count, 0) AS issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.attributed_issue_count, 0) ELSE NULLIF(COALESCE(c.attributed_issue_count, 0), 0) END AS attributed_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.opened_by_delivery_issue_count, 0) ELSE NULLIF(COALESCE(c.opened_by_delivery_issue_count, 0), 0) END AS opened_by_delivery_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.first_commit_issue_count, 0) ELSE NULLIF(COALESCE(c.first_commit_issue_count, 0), 0) END AS first_commit_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.commit_predates_creation_issue_count, 0) ELSE NULLIF(COALESCE(c.commit_predates_creation_issue_count, 0), 0) END AS commit_predates_creation_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.commit_after_delivery_issue_count, 0) ELSE NULLIF(COALESCE(c.commit_after_delivery_issue_count, 0), 0) END AS commit_after_delivery_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.work_observed_issue_count, 0) ELSE NULLIF(COALESCE(c.work_observed_issue_count, 0), 0) END AS work_observed_issue_count,
       CASE WHEN p.population <> 'brief start' THEN NULL WHEN v.complete = 1 THEN COALESCE(f.sample_count, 0) ELSE f.sample_count END AS pair_count,
       f.median_days * 24 AS median_offset_hours,
       CASE WHEN p.population <> 'brief start' THEN NULL WHEN v.complete = 1 THEN COALESCE(c.commit_before_entry_count, 0) ELSE NULLIF(COALESCE(c.commit_before_entry_count, 0), 0) END AS commit_before_entry_count,
       CASE WHEN p.population <> 'brief start' THEN NULL WHEN v.complete = 1 THEN COALESCE(c.commit_at_entry_count, 0) ELSE NULLIF(COALESCE(c.commit_at_entry_count, 0), 0) END AS commit_at_entry_count,
       CASE WHEN p.population <> 'brief start' THEN NULL WHEN v.complete = 1 THEN COALESCE(c.commit_after_entry_count, 0) ELSE NULLIF(COALESCE(c.commit_after_entry_count, 0), 0) END AS commit_after_entry_count,
       CASE WHEN v.commits_read_whole = 1 THEN 'complete' ELSE 'partial' END AS commit_link_coverage,
       CASE WHEN v.candidates_complete = 1 THEN COALESCE(c.single_candidate_issue_count, 0) ELSE NULLIF(COALESCE(c.single_candidate_issue_count, 0), 0) END AS single_candidate_issue_count,
       CASE WHEN v.candidates_complete = 1 THEN COALESCE(c.multiple_candidates_issue_count, 0) ELSE NULLIF(COALESCE(c.multiple_candidates_issue_count, 0), 0) END AS multiple_candidates_issue_count,
       CASE WHEN v.candidates_complete = 1 THEN COALESCE(c.no_candidate_issue_count, 0) ELSE NULLIF(COALESCE(c.no_candidate_issue_count, 0), 0) END AS no_candidate_issue_count,
       CASE WHEN v.candidates_complete = 1 THEN COALESCE(c.candidate_lookup_incomplete_issue_count, 0) ELSE NULLIF(COALESCE(c.candidate_lookup_incomplete_issue_count, 0), 0) END AS candidate_lookup_incomplete_issue_count,
       CASE WHEN v.candidates_complete = 1 THEN COALESCE(c.candidate_corroborates_issue_count, 0) ELSE NULLIF(COALESCE(c.candidate_corroborates_issue_count, 0), 0) END AS candidate_corroborates_issue_count,
       CASE WHEN v.candidates_complete = 1 THEN COALESCE(c.more_candidates_possible_issue_count, 0) ELSE NULLIF(COALESCE(c.more_candidates_possible_issue_count, 0), 0) END AS more_candidates_possible_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.no_first_commit_issue_count, 0) ELSE NULLIF(COALESCE(c.no_first_commit_issue_count, 0), 0) END AS no_first_commit_issue_count,
       CASE WHEN v.complete = 1 AND COALESCE(c.could_be_no_match, 0) = 0 THEN COALESCE(c.no_match_issue_count, 0) ELSE NULLIF(COALESCE(c.no_match_issue_count, 0), 0) END AS no_match_issue_count,
       COALESCE(c.no_match_search_incomplete_issue_count, 0) AS no_match_search_incomplete_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.outside_scope_issue_count, 0) ELSE NULLIF(COALESCE(c.outside_scope_issue_count, 0), 0) END AS outside_scope_issue_count,
       CASE WHEN v.complete = 1 AND COALESCE(c.could_be_candidate_only, 0) = 0 THEN COALESCE(c.candidate_only_issue_count, 0) ELSE NULLIF(COALESCE(c.candidate_only_issue_count, 0), 0) END AS candidate_only_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.conflicting_attribution_issue_count, 0) ELSE NULLIF(COALESCE(c.conflicting_attribution_issue_count, 0), 0) END AS conflicting_attribution_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.post_delivery_only_issue_count, 0) ELSE NULLIF(COALESCE(c.post_delivery_only_issue_count, 0), 0) END AS post_delivery_only_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.ambiguous_first_pr_issue_count, 0) ELSE NULLIF(COALESCE(c.ambiguous_first_pr_issue_count, 0), 0) END AS ambiguous_first_pr_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.missing_history_issue_count, 0) ELSE NULLIF(COALESCE(c.missing_history_issue_count, 0), 0) END AS missing_history_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.unusable_date_issue_count, 0) ELSE NULLIF(COALESCE(c.unusable_date_issue_count, 0), 0) END AS unusable_date_issue_count,
       COALESCE(c.commits_could_change_reason, 0) AS commits_could_change_reason_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.key_in_branch_issue_count, 0) ELSE NULLIF(COALESCE(c.key_in_branch_issue_count, 0), 0) END AS key_in_branch_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.key_in_title_issue_count, 0) ELSE NULLIF(COALESCE(c.key_in_title_issue_count, 0), 0) END AS key_in_title_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.jira_link_issue_count, 0) ELSE NULLIF(COALESCE(c.jira_link_issue_count, 0), 0) END AS jira_link_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.any_route_issue_count, 0) ELSE NULLIF(COALESCE(c.any_route_issue_count, 0), 0) END AS any_route_issue_count
FROM counted_in w
CROSS JOIN population p
JOIN resting v ON v.sprint_id IS w.sprint_id AND v.population = p.population
LEFT JOIN counted c ON c.sprint_id IS w.sprint_id AND c.population = p.population
LEFT JOIN duration_figures f ON p.population = 'brief start' AND f.scope = 'sprint' AND f.measure = 'first commit offset' AND f.sprint_id IS w.sprint_id
WHERE (SELECT first_commit_evidence FROM run) <> 'off';
