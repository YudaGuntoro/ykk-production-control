-- Back up and preflight duplicate (area_master_id, group_code) and external references to group_code.
-- MySQL DDL commits implicitly. This migration changes indexes only, preserving Group IDs and references.
SET @sql = IF((SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_groups' AND INDEX_NAME='uq_group_area_code')=0,
 'ALTER TABLE production_groups ADD UNIQUE INDEX uq_group_area_code (area_master_id, group_code)', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;
SELECT GROUP_CONCAT(CONCAT('DROP INDEX `', REPLACE(INDEX_NAME, '`', '``'), '`') SEPARATOR ', ') INTO @drops
FROM (SELECT INDEX_NAME FROM information_schema.STATISTICS
 WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_groups' AND NON_UNIQUE=0
 GROUP BY INDEX_NAME HAVING COUNT(*)=1 AND MAX(COLUMN_NAME)='group_code') AS old_indexes;
SET @sql = IF(@drops IS NULL, 'SELECT 1', CONCAT('ALTER TABLE production_groups ', @drops));
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;
