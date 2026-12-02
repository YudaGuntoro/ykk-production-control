-- Preserve existing work orders and operators: legacy records keep a NULL group.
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
SET @group_sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'production_groups' AND COLUMN_NAME = 'active_shift_key') = 0, 'ALTER TABLE production_groups ADD COLUMN active_shift_key VARCHAR(40) NULL', 'SELECT 1');
PREPARE group_stmt FROM @group_sql; EXECUTE group_stmt; DEALLOCATE PREPARE group_stmt;
SET @group_sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'production_work_orders' AND COLUMN_NAME = 'group_id') = 0, 'ALTER TABLE production_work_orders ADD COLUMN group_id INT NULL', 'SELECT 1');
PREPARE group_stmt FROM @group_sql; EXECUTE group_stmt; DEALLOCATE PREPARE group_stmt;
SET @group_sql = IF((SELECT COUNT(*) FROM information_schema.COLUMNS WHERE TABLE_SCHEMA = DATABASE() AND TABLE_NAME = 'production_active_operators' AND COLUMN_NAME = 'group_id') = 0, 'ALTER TABLE production_active_operators ADD COLUMN group_id INT NULL', 'SELECT 1');
PREPARE group_stmt FROM @group_sql; EXECUTE group_stmt; DEALLOCATE PREPARE group_stmt;
