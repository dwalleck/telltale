-- Not a metric view: one row per issue and duration, which only the metric views may read. It lists every duration a median or a P85 is taken of, so that the picking of the two is written
-- once (duration_figures) for every table of the report.
-- measure says what the duration is: 'cycle business' and 'cycle calendar' are the cycle time of an issue
-- delivered in the sprint, in business and in calendar days; 'status' is the business days an issue spent in
-- a status during the sprint (only if it spent any: owner decision D21). 'cycle business all buckets' is each
-- 'cycle business' duration once more with no bucket, so that a sprint's cycle time has one figure over all of
-- its point buckets (owner decision D166). Its rows are of a measure of their own, so they are in no group of
-- 'cycle business', whose figures stay those of each bucket.
-- What a duration is grouped by has a column of its own type, because one column for both would hold numbers
-- and text, and SQLite leaves the affinity of such a column of a compound SELECT unspecified: a join on it
-- could compare a number with text. bucket is the point bucket of a cycle time, a REAL (null for unestimated,
-- for every 'cycle business all buckets' row and for every 'status' row); status_id is the status of a time in
-- status, a TEXT (null for every cycle row);
-- pr_measure is the measure of a pull request wait (pr_measure), a TEXT, null for every other row, and
-- host_scope says whose pull requests a wait is among, a TEXT, null for every other row too.
-- scope 'sprint' has each duration under its own sprint. scope 'baseline' has the durations of the baseline
-- sprints (baseline_sprint) once more with no sprint, pooled: an issue that was in a status during two
-- baseline sprints is there once for each.
-- 'pr elapsed' and 'pr business' are the waits of pull requests (pr_wait), each wait once per clock: in elapsed
-- and in business days, under the sprint its end is counted in, or under no sprint when it is counted in none
-- (pr_wait.sprint_id is null). They are in scope 'sprint' only: pull request waits have no baseline. Each
-- wait is there twice per clock: under its own host (host_scope is pr_wait.host) and under host_scope
-- 'combined', with the waits of every host. So a combined figure is taken of the pooled waits themselves,
-- by the same picking as any other, and never of the hosts' figures.
-- 'first commit offset' is the signed offset of the first-commit evidence (first_commit_issue.offset_days):
-- an issue's first commit time minus its first entry into a work status, in elapsed days, negative when the
-- commit is the earlier. It is the one measure that can be below zero, and is ranked like any other. Only the
-- issues whose cycle starts with a brief visit are here (owner decision D125), each under its delivery sprint,
-- or under no sprint when it was delivered between sprints. It is in scope 'sprint' only.
CREATE VIEW duration_sample AS
WITH per_sprint AS (
    SELECT 'cycle business' AS measure, c.delivery_sprint_id AS sprint_id, CAST(c.point_bucket AS REAL) AS bucket, CAST(NULL AS TEXT) AS status_id, c.business_days AS days
    FROM issue_cycle c
    WHERE c.delivered = 1 AND c.business_days IS NOT NULL
    UNION ALL
    SELECT 'cycle calendar', c.delivery_sprint_id, CAST(c.point_bucket AS REAL), CAST(NULL AS TEXT), c.calendar_days
    FROM issue_cycle c
    WHERE c.delivered = 1 AND c.business_days IS NOT NULL
    UNION ALL
    SELECT 'cycle business all buckets', c.delivery_sprint_id, CAST(NULL AS REAL), CAST(NULL AS TEXT), c.business_days
    FROM issue_cycle c
    WHERE c.delivered = 1 AND c.business_days IS NOT NULL
    UNION ALL
    SELECT 'status', t.sprint_id, CAST(NULL AS REAL), CAST(t.status_id AS TEXT), t.business_days
    FROM time_in_status_issue t
),
pr_scoped AS (
    SELECT w.host AS host_scope, w.measure, w.sprint_id, w.elapsed_days, w.business_days
    FROM pr_wait w
    UNION ALL
    SELECT 'combined', w.measure, w.sprint_id, w.elapsed_days, w.business_days
    FROM pr_wait w
)
SELECT 'sprint' AS scope, p.measure, p.sprint_id, p.bucket, p.status_id, CAST(NULL AS TEXT) AS pr_measure, CAST(NULL AS TEXT) AS host_scope, p.days
FROM per_sprint p
UNION ALL
SELECT 'baseline', p.measure, NULL, p.bucket, p.status_id, CAST(NULL AS TEXT), CAST(NULL AS TEXT), p.days
FROM per_sprint p
JOIN baseline_sprint b ON b.sprint_id = p.sprint_id
UNION ALL
SELECT 'sprint', 'pr elapsed', w.sprint_id, CAST(NULL AS REAL), CAST(NULL AS TEXT), w.measure, w.host_scope, w.elapsed_days
FROM pr_scoped w
UNION ALL
SELECT 'sprint', 'pr business', w.sprint_id, CAST(NULL AS REAL), CAST(NULL AS TEXT), w.measure, w.host_scope, w.business_days
FROM pr_scoped w
UNION ALL
SELECT 'sprint', 'first commit offset', c.delivery_sprint_id, CAST(NULL AS REAL), CAST(NULL AS TEXT), CAST(NULL AS TEXT), CAST(NULL AS TEXT), e.offset_days
FROM first_commit_issue e
JOIN issue_cycle c ON c.issue_id = e.issue_id
WHERE e.offset_days IS NOT NULL AND c.starts_with_brief_visit = 1;
