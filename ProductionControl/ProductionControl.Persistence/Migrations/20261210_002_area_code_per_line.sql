-- Back up and preflight duplicates (including NULL Line) and foreign keys to line_no first.
-- MySQL DDL implicitly commits. Preserve IDs and data; do not resolve conflicts automatically.
SET @sql = IF((SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='line_master' AND INDEX_NAME='uq_area_parent_code')=0,
 'ALTER TABLE line_master ADD UNIQUE INDEX uq_area_parent_code (parent_line_id, line_no)', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;

-- Installation-specific names: remove only single-column unique Area No indexes.
SELECT GROUP_CONCAT(CONCAT('DROP INDEX `', REPLACE(INDEX_NAME, '`', '``'), '`') SEPARATOR ', ') INTO @drops
FROM (SELECT INDEX_NAME FROM information_schema.STATISTICS
 WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='line_master' AND NON_UNIQUE=0
 GROUP BY INDEX_NAME HAVING COUNT(*)=1 AND MAX(COLUMN_NAME)='line_no') AS old_indexes;
SET @sql = IF(@drops IS NULL, 'SELECT 1', CONCAT('ALTER TABLE line_master ', @drops));
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;
