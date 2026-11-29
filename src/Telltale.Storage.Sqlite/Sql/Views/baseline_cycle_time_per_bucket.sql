-- The baseline's cycle time by point bucket (GLOSSARY: Baseline): the median and P85 of the cycle times of all
-- issues delivered in the baseline sprints, pooled together. One row per bucket that has at least one such
-- cycle time; point_bucket is null for unestimated issues. No row when no baseline is configured. The
-- baseline sprints are the rows of baseline_sprint. The median and the P85 are duration_figures', taken of
-- its 'baseline' scope. There is no issue count.
CREATE VIEW baseline_cycle_time_per_bucket AS
SELECT business.bucket      AS point_bucket,
       business.median_days AS median_business_days,
       business.p85_days    AS p85_business_days,
       calendar.median_days AS median_calendar_days,
       calendar.p85_days    AS p85_calendar_days
FROM duration_figures business
JOIN duration_figures calendar ON calendar.scope = 'baseline' AND calendar.measure = 'cycle calendar' AND calendar.bucket IS business.bucket
WHERE business.scope = 'baseline' AND business.measure = 'cycle business';
