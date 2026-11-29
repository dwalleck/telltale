-- Brief visits (GLOSSARY: Brief visit; owner decisions D58 to D62). Per sprint and status listed in
-- briefVisitThresholds that had a time in status row before any brief visit was left out: the status's
-- threshold in minutes, and how many of the issues in that row have at least one brief visit to the status
-- that counts toward the sprint (brief_visit). Which issues were in that row is time_in_status_issue_recorded's
-- to say (owner decisions D21, D93), so the count is never larger than the row's number of issues. While brief
-- visits are counted and nothing is left out (GLOSSARY: Treatment), that row is the status's row in
-- time_in_status_per_sprint. When they are left out of time in status, the row there is of what remains, and
-- this view still has a row for a status whose every issue was left out, so that the count explains it.
-- Order by board_position for board order. No figure of any other view is changed by this one.
-- The listed statuses and their thresholds are the ones the rebuild recorded (run.brief_visit_thresholds):
-- this view never reads the configuration. With no status listed it has no rows.
-- A done status has no row here, as it has none in time_in_status_per_sprint. A count of nothing is 0.
-- The number of issues left out of the row (GLOSSARY: Treatment; owner decisions D84, D95, D98):
-- left_out_issue_count is how many of the issues that were in the row before anything was left out are not
-- in the status's row in time_in_status_per_sprint, because their only business time in the status was brief
-- visits. Each of them is among the issues with a brief visit. It is measured only when the rebuild left brief
-- visits out of time in status (brief_visit_treatment): while they are counted nothing is left out and the
-- number is null. When they are left out, a number of nothing is 0. A row of this view with no row in
-- time_in_status_per_sprint shows that every issue of the status was left out.
-- No count is withheld for the number of people behind it (ADR-0009), and the view reads no person.
CREATE VIEW brief_visits_per_sprint AS
WITH threshold AS (
    SELECT CAST(j.key AS TEXT) AS status_id, CAST(j.value AS REAL) AS threshold_minutes
    FROM json_each((SELECT brief_visit_thresholds FROM run)) j
),
-- The rows the counts are measured against: one per sprint and status some issue spent business time in, as
-- recorded. It says which sprints and statuses have a row here, and nothing about a row's figures.
recorded_row AS (
    SELECT DISTINCT t.sprint_id, t.status_id
    FROM time_in_status_issue_recorded t
),
counted AS (
    SELECT v.sprint_id,
           v.status_id,
           COUNT(*) AS issues
    FROM brief_visit v
    JOIN time_in_status_issue_recorded t ON t.issue_id = v.issue_id AND t.sprint_id = v.sprint_id AND t.status_id = v.status_id
    GROUP BY v.sprint_id, v.status_id
),
-- Whether the rebuild left brief visits out of time in status: the treatment it recorded, never the
-- configuration's, read from the one view that gives it.
treatment AS (
    SELECT time_in_status = 'exclude' AS leaves_out
    FROM brief_visit_treatment
),
-- The issues left out of a row: in it before anything was left out, and not in what remains.
left_out AS (
    SELECT r.sprint_id,
           r.status_id,
           COUNT(*) AS issues
    FROM time_in_status_issue_recorded r
    WHERE NOT EXISTS (
        SELECT 1
        FROM time_in_status_issue m
        WHERE m.issue_id = r.issue_id AND m.sprint_id = r.sprint_id AND m.status_id = r.status_id
    )
    GROUP BY r.sprint_id, r.status_id
)
-- The counted issues and the rows are read from the one view (time_in_status_issue_recorded), so the counted
-- issues are always among the row's issues.
-- Which sprint and status may have a row (a status that is not done), and the status's name and position,
-- are read from the one view that states them (sprint_status_row), as time_in_status_per_sprint reads them:
-- this view cannot take them from that view, whose rows are of what remains.
SELECT r.sprint_id,
       r.status_id,
       p.status_name,
       p.board_position,
       h.threshold_minutes,
       COALESCE(c.issues, 0) AS brief_visit_issue_count,
       -- While brief visits are counted there is no number.
       CASE WHEN treatment.leaves_out THEN COALESCE(l.issues, 0) END AS left_out_issue_count
FROM recorded_row r
JOIN threshold h ON h.status_id = r.status_id
JOIN sprint_status_row p ON p.sprint_id = r.sprint_id AND p.status_id = r.status_id
LEFT JOIN counted c ON c.sprint_id = r.sprint_id AND c.status_id = r.status_id
LEFT JOIN left_out l ON l.sprint_id = r.sprint_id AND l.status_id = r.status_id
CROSS JOIN treatment;
