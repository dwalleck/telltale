-- The board's statuses with the work role (statusRoles in the configuration, as the rebuild recorded it in
-- board_status), one row each, whether or not any issue was ever in one. status_name is Jira's name for the
-- status, or its ID when Jira lists none, as the time in status table names it, and board_position is board
-- order. The rows of the sprint summary are these, in this order, then cycle time (owner decision D165). The
-- view holds no figure, and nothing about a person or an issue.
CREATE VIEW board_work_status AS
SELECT b.status_id,
       COALESCE(s.name, b.status_id) AS status_name,
       b.position                    AS board_position
FROM board_status b
LEFT JOIN status s ON s.status_id = b.status_id
WHERE b.is_work = 1;
