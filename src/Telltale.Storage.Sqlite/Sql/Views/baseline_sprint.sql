-- The baseline sprints (GLOSSARY: Baseline): one row for each sprint of the list the rebuild recorded
-- (run.baseline_sprint_ids, a JSON array); no row when no baseline is configured. The baseline figures pool
-- over these rows (duration_sample) and never read the list themselves. Derive refuses a list with a sprint
-- that is not completed or has no sprint window, so every row here is a sprint that counts.
CREATE VIEW baseline_sprint AS
SELECT b.value AS sprint_id
FROM json_each((SELECT baseline_sprint_ids FROM run)) b;
