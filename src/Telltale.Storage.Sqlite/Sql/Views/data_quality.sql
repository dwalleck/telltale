-- One row for the report's method note and footer: the as-of time of the rebuild and the time zone its
-- business days were counted in, how many issues have at least one changelog anomaly, and how many were
-- delivered outside every sprint window. Both counts are over the whole store, since an issue delivered
-- between sprints belongs to no sprint. A count of nothing is 0. They are counts only: the view reads no
-- person.
CREATE VIEW data_quality AS
SELECT (SELECT as_of FROM run) AS as_of,
       (SELECT time_zone FROM run) AS time_zone,
       (SELECT COUNT(DISTINCT a.issue_id) FROM anomaly a) AS anomaly_issue_count,
       (SELECT COUNT(*) FROM issue_cycle c WHERE c.delivered = 1 AND c.delivery_sprint_id IS NULL) AS delivered_between_sprints_count;
