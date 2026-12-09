-- Add Line -> Area -> Group without renumbering areas or changing existing references.
-- Legacy line_master contains Areas. No existing Area is assigned automatically.
CREATE TABLE IF NOT EXISTS production_lines (
    id INT AUTO_INCREMENT PRIMARY KEY,
    name VARCHAR(50) NOT NULL,
    UNIQUE KEY uq_production_lines_name (name)
);
INSERT INTO production_lines (name)
SELECT seed.name FROM (SELECT 'LINE 1' AS name UNION ALL SELECT 'LINE 2') AS seed
WHERE NOT EXISTS (SELECT 1 FROM production_lines);

SET @sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'line_master' AND COLUMN_NAME = 'parent_line_id') = 0,
    'ALTER TABLE line_master ADD COLUMN parent_line_id INT NULL', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;

SET @sql = IF((SELECT COUNT(*) FROM information_schema.TABLE_CONSTRAINTS WHERE CONSTRAINT_SCHEMA = DATABASE() AND TABLE_NAME = 'line_master' AND CONSTRAINT_NAME = 'fk_area_parent_line') = 0,
    'ALTER TABLE line_master ADD CONSTRAINT fk_area_parent_line FOREIGN KEY (parent_line_id) REFERENCES production_lines(id)', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;

SET @sql = IF((SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'line_master' AND INDEX_NAME = 'uq_area_parent_name') = 0,
    'ALTER TABLE line_master ADD UNIQUE INDEX uq_area_parent_name (parent_line_id, line_name)', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;

-- Index names vary between installations; remove only single-column unique Area Name indexes.
SELECT GROUP_CONCAT(CONCAT('DROP INDEX `', REPLACE(INDEX_NAME, '`', '``'), '`') SEPARATOR ', ') INTO @drops
FROM (
    SELECT INDEX_NAME FROM information_schema.STATISTICS
    WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'line_master' AND NON_UNIQUE = 0
    GROUP BY INDEX_NAME HAVING COUNT(*) = 1 AND MAX(COLUMN_NAME) = 'line_name'
) old_name_indexes;
SET @sql = IF(@drops IS NULL, 'SELECT 1', CONCAT('ALTER TABLE line_master ', @drops));
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;
