-- CONDITIONAL MIGRATION: eee66db -> preview 52b2339, MySQL 8.
-- Apply only after verifying the actual deployed commit and the preflight results.
-- Select the target database in the SQL client first and take a verified backup.
-- Existing groups/columns must match the expected definitions; IF NOT EXISTS does
-- not repair an incompatible existing table. DDL commits implicitly in MySQL.
-- This script does not delete, update, or rewrite existing rows.
--
-- STOP before running this script if either row returned by this check conflicts:
-- SELECT id, status_group, status_code, status_name, is_active
-- FROM status_masters
-- WHERE id = 4 OR (status_group = 'PRODUCTION_WORK_ORDER' AND status_code = 'REMAINING');
-- Acceptable: no rows, or exactly one row with id=4, status_group=
-- PRODUCTION_WORK_ORDER, status_code=REMAINING and is_active=1.
-- Also confirm line_master, operator_master, production_work_orders,
-- production_active_operators, status_masters and role_page_access already exist.

CREATE TABLE IF NOT EXISTS production_groups (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    group_code VARCHAR(50) NOT NULL,
    group_name VARCHAR(150) NOT NULL,
    area_master_id INT NOT NULL,
    workstation VARCHAR(150) NULL,
    is_active TINYINT(1) NOT NULL DEFAULT 1,
    active_shift_key VARCHAR(40) NULL,
    UNIQUE KEY uq_production_groups_code (group_code),
    KEY ix_production_groups_area (area_master_id),
    CONSTRAINT fk_production_groups_area FOREIGN KEY (area_master_id) REFERENCES line_master(id)
);

CREATE TABLE IF NOT EXISTS production_group_members (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    group_id INT NOT NULL,
    pic_card_id INT NOT NULL,
    UNIQUE KEY uq_production_group_member (group_id, pic_card_id),
    CONSTRAINT fk_production_group_member_group FOREIGN KEY (group_id) REFERENCES production_groups(id),
    CONSTRAINT fk_production_group_member_pic FOREIGN KEY (pic_card_id) REFERENCES operator_master(id)
);

-- If a column already exists, its current definition is retained.
SET @preview_sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_groups' AND COLUMN_NAME='active_shift_key')=0,
  'ALTER TABLE production_groups ADD COLUMN active_shift_key VARCHAR(40) NULL', 'SELECT 1');
PREPARE preview_stmt FROM @preview_sql; EXECUTE preview_stmt; DEALLOCATE PREPARE preview_stmt;
SET @preview_sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_work_orders' AND COLUMN_NAME='group_id')=0,
  'ALTER TABLE production_work_orders ADD COLUMN group_id INT NULL', 'SELECT 1');
PREPARE preview_stmt FROM @preview_sql; EXECUTE preview_stmt; DEALLOCATE PREPARE preview_stmt;
SET @preview_sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_active_operators' AND COLUMN_NAME='group_id')=0,
  'ALTER TABLE production_active_operators ADD COLUMN group_id INT NULL', 'SELECT 1');
PREPARE preview_stmt FROM @preview_sql; EXECUTE preview_stmt; DEALLOCATE PREPARE preview_stmt;

-- This never overwrites existing statuses. A conflict must be resolved separately.
INSERT INTO status_masters (id, status_group, status_code, status_name, is_active)
SELECT 4, 'PRODUCTION_WORK_ORDER', 'REMAINING', 'Remaining', 1
WHERE NOT EXISTS (SELECT 1 FROM status_masters WHERE id=4)
  AND NOT EXISTS (SELECT 1 FROM status_masters WHERE status_group='PRODUCTION_WORK_ORDER' AND status_code='REMAINING');

-- Add only missing permissions, retaining existing access decisions.
INSERT INTO role_page_access (role_id, page_key, can_access)
SELECT old.role_id, 'group_master', old.can_access
FROM role_page_access old
WHERE old.page_key='line_master'
  AND NOT EXISTS (SELECT 1 FROM role_page_access existing WHERE existing.role_id=old.role_id AND existing.page_key='group_master');
INSERT INTO role_page_access (role_id, page_key, can_access)
SELECT old.role_id, 'remaining_history', old.can_access
FROM role_page_access old
WHERE old.page_key='production_history'
  AND NOT EXISTS (SELECT 1 FROM role_page_access existing WHERE existing.role_id=old.role_id AND existing.page_key='remaining_history');
