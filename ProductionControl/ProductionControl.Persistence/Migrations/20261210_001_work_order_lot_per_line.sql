-- Apply after a verified backup and schema preflight. MySQL DDL commits implicitly.
-- Adds an identity column; existing IDs, status, history, Lot, and Line stay unchanged.
-- Unique index creation stops on duplicate Lot+Line or Order+Line; resolve conflicts
-- with the business owner, never delete or merge work orders automatically.
SET @sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_work_orders' AND COLUMN_NAME='lot_identity')=0,
 'ALTER TABLE production_work_orders ADD COLUMN lot_identity VARCHAR(80) NULL', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;

UPDATE production_work_orders AS wo
JOIN release_production_order_details AS detail ON detail.production_work_order_id=wo.id
SET wo.lot_identity = NULLIF(TRIM(detail.lot_no), '')
WHERE wo.lot_identity IS NULL AND NULLIF(TRIM(detail.lot_no), '') IS NOT NULL;

SET @sql = IF((SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_work_orders' AND INDEX_NAME='uq_work_orders_line_lot')=0,
 'ALTER TABLE production_work_orders ADD UNIQUE INDEX uq_work_orders_line_lot (line_code, lot_identity)', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;
SET @sql = IF((SELECT COUNT(*) FROM information_schema.STATISTICS WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_work_orders' AND INDEX_NAME='uq_work_orders_line_order')=0,
 'ALTER TABLE production_work_orders ADD UNIQUE INDEX uq_work_orders_line_order (line_code, order_number)', 'SELECT 1');
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;

-- Legacy deployments may name their global unique Order No index differently.
SELECT GROUP_CONCAT(CONCAT('DROP INDEX `', REPLACE(INDEX_NAME, '`', '``'), '`') SEPARATOR ', ') INTO @drops
FROM (SELECT INDEX_NAME FROM information_schema.STATISTICS
 WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='production_work_orders' AND NON_UNIQUE=0
 GROUP BY INDEX_NAME HAVING COUNT(*)=1 AND MAX(COLUMN_NAME)='order_number') AS old_indexes;
SET @sql = IF(@drops IS NULL, 'SELECT 1', CONCAT('ALTER TABLE production_work_orders ', @drops));
PREPARE stmt FROM @sql; EXECUTE stmt; DEALLOCATE PREPARE stmt;
