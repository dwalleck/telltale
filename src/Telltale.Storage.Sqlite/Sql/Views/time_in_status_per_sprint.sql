-- Per sprint and status: how many issues spent time in the status during the sprint, their median
-- business days (duration_figures' median), and their total business days. A status no issue spent business time in has no row. Order by board_position for board order.
-- p85_business_days is the P85 of the same issues' business days (duration_figures' P85), for the sprint
-- summary (owner decision D165); the report's time in status table does not show it.
-- Statuses with the done role are left out: an issue in one is not waiting on the team. Their time
-- stays in sprint_status_time and status_interval. Which sprint and status may have a row, and the row's
-- name and position, are sprint_status_row's to say, for this view and for brief_visits_per_sprint.
-- The counts are of every issue that spent time in a status, delivered or not. No figure is withheld for
-- the number of people behind it (ADR-0009), and the view reads no person.
CREATE VIEW time_in_status_per_sprint AS
WITH status_time AS (
    SELECT t.sprint_id,
           t.status_id,
           COUNT(*) AS issue_count,
           SUM(t.business_days) AS total_business_days
    -- An issue counts toward a status only if it spent business time there (owner decision D21):
    -- time_in_status_issue says which issues those are once any brief visit has been left out, for this view,
    -- for duration_sample and through it the baseline. brief_visits_per_sprint measures its count against the
    -- row before anything was left out (time_in_status_issue_recorded, owner decision D93), and reads this one
    -- only to tell which issues were left out.
    FROM time_in_status_issue t
    GROUP BY t.sprint_id, t.status_id
)
SELECT st.sprint_id,
       st.status_id,
       r.status_name,
       r.board_position,
       st.issue_count,
       f.median_days AS median_business_days,
       st.total_business_days,
       f.p85_days AS p85_business_days
FROM status_time st
JOIN sprint_status_row r ON r.sprint_id = st.sprint_id AND r.status_id = st.status_id
JOIN duration_figures f ON f.scope = 'sprint' AND f.measure = 'status' AND f.sprint_id = st.sprint_id AND CAST(f.status_id AS TEXT) = CAST(st.status_id AS TEXT);
