-- The baseline's cycle time, all point buckets together (GLOSSARY: Baseline; owner decision D166): the median
-- and the P85, in business days, of the cycle times of all issues delivered in the baseline sprints, pooled
-- together. One row when a baseline sprint has at least one cycle time; no row otherwise, and none when no
-- baseline is configured. The figures are duration_figures' of its measure 'cycle business all buckets', taken
-- of its 'baseline' scope. There is no issue count.
CREATE VIEW baseline_cycle_time_all_buckets AS
SELECT f.median_days AS median_business_days,
       f.p85_days    AS p85_business_days
FROM duration_figures f
WHERE f.scope = 'baseline' AND f.measure = 'cycle business all buckets';
