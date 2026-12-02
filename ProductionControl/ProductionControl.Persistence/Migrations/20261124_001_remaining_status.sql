INSERT INTO status_masters (id, status_group, status_code, status_name, is_active)
VALUES (4, 'PRODUCTION_WORK_ORDER', 'REMAINING', 'Remaining', 1)
ON DUPLICATE KEY UPDATE status_name = VALUES(status_name), is_active = VALUES(is_active);
