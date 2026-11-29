-- Cycle time of the issues delivered in each sprint, by point bucket. One row per sprint and bucket that has
-- at least one cycle time; point_bucket is null for unestimated issues. issue_count is the number of cycle
-- times behind the figures: a delivered issue that never entered a work status has none and is not in it,
-- and neither is one whose cycle starts with a brief visit when the treatment for cycle time leaves such
-- cycles out (GLOSSARY: Treatment; owner decision D85). Derive decides which issues have a cycle time
-- (issue_cycle); this view reads what it stored.
--
-- The median and the P85 are duration_figures' (how each is picked is said there), for business and for
-- calendar days, which are ranked separately. No figure is withheld for the number of people behind it
-- (ADR-0009), and the view reads no person.
CREATE VIEW cycle_time_per_sprint_and_bucket AS
WITH bucket AS (
    SELECT c.delivery_sprint_id AS sprint_id,
           c.point_bucket,
           COUNT(*) AS issue_count
    FROM issue_cycle c
    -- An inner join: an issue delivered between sprints has no sprint, so it is in no row.
    JOIN sprint_window w ON w.sprint_id = c.delivery_sprint_id
    WHERE c.delivered = 1 AND c.business_days IS NOT NULL
    GROUP BY c.delivery_sprint_id, c.point_bucket
)
SELECT b.sprint_id,
       b.point_bucket,
       b.issue_count,
       business.median_days AS median_business_days,
       business.p85_days    AS p85_business_days,
       calendar.median_days AS median_calendar_days,
       calendar.p85_days    AS p85_calendar_days
FROM bucket b
JOIN duration_figures business ON business.scope = 'sprint' AND business.measure = 'cycle business' AND business.sprint_id = b.sprint_id AND business.bucket IS CAST(b.point_bucket AS REAL)
JOIN duration_figures calendar ON calendar.scope = 'sprint' AND calendar.measure = 'cycle calendar' AND calendar.sprint_id = b.sprint_id AND calendar.bucket IS CAST(b.point_bucket AS REAL);
