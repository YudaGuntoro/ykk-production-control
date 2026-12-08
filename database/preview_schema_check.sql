-- Read-only check for the group/operator changes after preview commit 606d887.
-- First select the existing target database in your SQL client.
-- This checks presence only, not column types, indexes, constraints or data integrity.
SELECT DATABASE() AS selected_database, VERSION() AS mysql_version;

SELECT required.table_name, required.column_name,
       CASE WHEN c.COLUMN_NAME IS NULL THEN 'MISSING' ELSE 'OK' END AS status,
       c.COLUMN_TYPE, c.IS_NULLABLE
FROM (
    SELECT 'line_master' AS table_name, 'id' AS column_name
    UNION ALL SELECT 'line_master', 'line_name'
    UNION ALL SELECT 'line_master', 'is_active'
    UNION ALL SELECT 'production_groups', 'id'
    UNION ALL SELECT 'production_groups', 'group_code'
    UNION ALL SELECT 'production_groups', 'area_master_id'
    UNION ALL SELECT 'production_groups', 'is_active'
    UNION ALL SELECT 'production_groups', 'active_shift_key'
    UNION ALL SELECT 'production_group_members', 'group_id'
    UNION ALL SELECT 'production_group_members', 'pic_card_id'
    UNION ALL SELECT 'operator_master', 'id'
    UNION ALL SELECT 'operator_master', 'full_name'
    UNION ALL SELECT 'operator_master', 'employee_no'
    UNION ALL SELECT 'operator_master', 'is_active'
    UNION ALL SELECT 'shift_masters', 'id'
    UNION ALL SELECT 'shift_masters', 'start_schedule'
    UNION ALL SELECT 'shift_masters', 'finish_schedule'
    UNION ALL SELECT 'shift_masters', 'is_active'
    UNION ALL SELECT 'production_active_operators', 'id'
    UNION ALL SELECT 'production_active_operators', 'group_id'
    UNION ALL SELECT 'production_active_operators', 'pic_card_id'
    UNION ALL SELECT 'production_active_operators', 'shift_master_id'
    UNION ALL SELECT 'production_active_operators', 'is_active'
    UNION ALL SELECT 'production_active_operators', 'scanned_at'
    UNION ALL SELECT 'production_active_operators', 'removed_at'
    UNION ALL SELECT 'production_work_orders', 'id'
    UNION ALL SELECT 'production_work_orders', 'group_id'
    UNION ALL SELECT 'production_work_orders', 'status_master_id'
    UNION ALL SELECT 'production_work_order_operators', 'production_active_operator_id'
    UNION ALL SELECT 'production_work_order_operators', 'pic_card_id'
    UNION ALL SELECT 'production_work_order_operators', 'shift_master_id'
    UNION ALL SELECT 'production_work_order_operators', 'is_active'
) AS required
LEFT JOIN information_schema.COLUMNS c
  ON c.TABLE_SCHEMA = DATABASE()
 AND c.TABLE_NAME = required.table_name
 AND c.COLUMN_NAME = required.column_name
ORDER BY required.table_name, required.column_name;
