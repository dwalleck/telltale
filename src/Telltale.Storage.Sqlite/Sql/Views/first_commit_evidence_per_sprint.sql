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
-- configured repository for which exactly one issue key was found, the issue's); opened_by_delivery_issue_count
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
-- pair_count and median_offset_hours are given for 'brief start' and are null for every other population
-- (owner decision D125). pair_count is the number of issues that have both a first commit time that is not
-- after the delivery and a first entry into a work status, and median_offset_hours the median of first commit
-- time minus that entry, in elapsed hours: negative when the commit is the earlier. The entry is the one Jira recorded, also for an issue
-- whose cycle time the treatment leaves out. The median is duration_figures', picked as every median is.
--
-- coverage says what the counts rest on: 'complete' when every source of the evidence (first_commit_source)
-- was read whole, and 'partial' otherwise, also when a host's pull requests are collected from a start date
-- and the sprint began before it (owner decision D124; the row with no sprint is 'partial' whenever there is
-- such a date). Under 'complete' a count of nothing is 0. Under 'partial' a count other than issue_count is
-- null where the store holds nothing: what a source that was not read would add is not known, and is not zero.
-- A row with no issue in it rests on no source (owner decision D131): commit_after_delivery_issue_count and
-- work_observed_issue_count are 0 in such a row, under either coverage.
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
member AS (
    SELECT p.population, c.delivery_sprint_id AS sprint_id, e.attributed_pr_count, e.opened_by_delivery_pr_count, e.first_commit, e.commit_predates_creation,
           e.commit_after_delivery, e.work_observed_by
    FROM first_commit_issue e
    JOIN issue_cycle c ON c.issue_id = e.issue_id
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
           SUM(m.work_observed_by IS NOT NULL)    AS work_observed_issue_count
    FROM member m
    GROUP BY m.population, m.sprint_id
),
covered AS (
    SELECT w.sprint_id,
           COALESCE(MIN(s.state = 'read' AND (s.collect_from IS NULL OR (w.sprint_id IS NOT NULL AND w.started >= s.collect_from))), 0) AS complete
    FROM counted_in w
    LEFT JOIN first_commit_source s ON 1 = 1
    GROUP BY w.sprint_id
)
SELECT w.sprint_id,
       p.population,
       p.position AS population_position,
       CASE WHEN v.complete = 1 THEN 'complete' ELSE 'partial' END AS coverage,
       COALESCE(c.issue_count, 0) AS issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.attributed_issue_count, 0) ELSE NULLIF(COALESCE(c.attributed_issue_count, 0), 0) END AS attributed_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.opened_by_delivery_issue_count, 0) ELSE NULLIF(COALESCE(c.opened_by_delivery_issue_count, 0), 0) END AS opened_by_delivery_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.first_commit_issue_count, 0) ELSE NULLIF(COALESCE(c.first_commit_issue_count, 0), 0) END AS first_commit_issue_count,
       CASE WHEN v.complete = 1 THEN COALESCE(c.commit_predates_creation_issue_count, 0) ELSE NULLIF(COALESCE(c.commit_predates_creation_issue_count, 0), 0) END AS commit_predates_creation_issue_count,
       CASE WHEN v.complete = 1 OR COALESCE(c.issue_count, 0) = 0 THEN COALESCE(c.commit_after_delivery_issue_count, 0) ELSE NULLIF(COALESCE(c.commit_after_delivery_issue_count, 0), 0) END AS commit_after_delivery_issue_count,
       CASE WHEN v.complete = 1 OR COALESCE(c.issue_count, 0) = 0 THEN COALESCE(c.work_observed_issue_count, 0) ELSE NULLIF(COALESCE(c.work_observed_issue_count, 0), 0) END AS work_observed_issue_count,
       CASE WHEN p.population <> 'brief start' THEN NULL WHEN v.complete = 1 THEN COALESCE(f.sample_count, 0) ELSE f.sample_count END AS pair_count,
       f.median_days * 24 AS median_offset_hours
FROM counted_in w
CROSS JOIN population p
JOIN covered v ON v.sprint_id IS w.sprint_id
LEFT JOIN counted c ON c.sprint_id IS w.sprint_id AND c.population = p.population
LEFT JOIN duration_figures f ON p.population = 'brief start' AND f.scope = 'sprint' AND f.measure = 'first commit offset' AND f.sprint_id IS w.sprint_id
WHERE (SELECT first_commit_evidence FROM run) <> 'off';
