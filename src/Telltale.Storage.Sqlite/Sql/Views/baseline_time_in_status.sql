-- The baseline's time in status (GLOSSARY: Baseline): per status, the median business days issues spent in it
-- during the baseline sprints, pooled together. An issue that was in a status during two baseline sprints
-- counts once for each, with its time in that sprint. One row per status some issue spent business time in
-- during a baseline sprint; done-role statuses are left out, as in time_in_status_per_sprint. No row when no
-- baseline is configured. Order by board_position for board order. There is no issue count.
-- p85_business_days is the P85 of the same pooled durations, for the sprint summary (owner decision D165); the
-- report's time in status table does not show it.
CREATE VIEW baseline_time_in_status AS
SELECT f.status_id,
       COALESCE(s.name, f.status_id)  AS status_name,
       b.position                     AS board_position,
       f.median_days                  AS median_business_days,
       f.p85_days                     AS p85_business_days
FROM duration_figures f
JOIN board_status b ON CAST(b.status_id AS TEXT) = CAST(f.status_id AS TEXT)
LEFT JOIN status s ON CAST(s.status_id AS TEXT) = CAST(f.status_id AS TEXT)
WHERE f.scope = 'baseline' AND f.measure = 'status'
  AND b.is_done = 0;
