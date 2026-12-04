-- Cycle time of the issues delivered in each sprint, all point buckets together (owner decision D166): one row
-- per sprint that has at least one cycle time. issue_count is the number of cycle times behind the figures, the
-- sum of the sprint's issue_count in cycle_time_per_sprint_and_bucket: the issues with a cycle time are the same
-- (issue_cycle decides them, and the treatment for cycle time with it), only not divided by bucket. The median
-- and the P85, in business days, are duration_figures' of its measure 'cycle business all buckets'. It is a
-- summary figure, not a success criterion: the evaluation reads cycle time by point bucket. No figure is
-- withheld for the number of people behind it (ADR-0009), and the view reads no person.
CREATE VIEW cycle_time_all_buckets_per_sprint AS
WITH delivered AS (
    SELECT c.delivery_sprint_id AS sprint_id,
           COUNT(*) AS issue_count
    FROM issue_cycle c
    -- An inner join: an issue delivered between sprints has no sprint, so it is in no row.
    JOIN sprint_window w ON w.sprint_id = c.delivery_sprint_id
    WHERE c.delivered = 1 AND c.business_days IS NOT NULL
    GROUP BY c.delivery_sprint_id
)
SELECT d.sprint_id,
       d.issue_count,
       f.median_days AS median_business_days,
       f.p85_days    AS p85_business_days
FROM delivered d
JOIN duration_figures f ON f.scope = 'sprint' AND f.measure = 'cycle business all buckets' AND f.sprint_id = d.sprint_id;
