-- Cycles that start with a brief visit (GLOSSARY: Brief visit, Cycle time; owner decisions D87 and D90). Per
-- sprint that counts: how many of the issues delivered in the sprint have a cycle that starts with a brief
-- visit (issue_cycle.starts_with_brief_visit, which derive decides: the stay that begins at the cycle's start
-- is a brief visit under its status's threshold). The number says how many cycles start when the board was
-- updated and not when the work started (owner decision D107): that usually makes a cycle too short, and
-- where an issue was moved into a work status and straight back out before the work began (D91) it makes
-- it too long. It is the same whatever the treatment for cycle time (GLOSSARY: Treatment): under count the issues
-- it counts are in the cycle time figures, and under exclude they have no cycle time (owner decision D85).
-- No figure of any other view is changed by this one.
-- The view has rows only when a status listed in briefVisitThresholds has the work role: a cycle starts in a
-- work status, so with none listed no cycle can start with a brief visit, and a row would say nothing. The
-- listed statuses are the ones the rebuild recorded (run.brief_visit_thresholds) and their roles are
-- board_status's: this view never reads the configuration.
-- A count of nothing is 0. No count is withheld for the number of people behind it (ADR-0009), and the view
-- reads no person.
CREATE VIEW cycle_starts_with_brief_visit_per_sprint AS
SELECT w.sprint_id,
       (SELECT COUNT(*)
        FROM issue_cycle c
        WHERE c.delivery_sprint_id = w.sprint_id AND c.delivered = 1 AND c.starts_with_brief_visit = 1) AS issue_count
FROM sprint_window w
WHERE EXISTS (
    SELECT 1
    FROM json_each((SELECT brief_visit_thresholds FROM run)) j
    JOIN board_status b ON b.status_id = CAST(j.key AS TEXT)
    WHERE b.is_work = 1
);
