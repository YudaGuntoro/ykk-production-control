-- Preserve existing page permissions when splitting the two previously shared keys.
INSERT IGNORE INTO role_page_access (role_id, page_key, can_access)
SELECT role_id, 'group_master', can_access
FROM role_page_access WHERE page_key = 'line_master';

INSERT IGNORE INTO role_page_access (role_id, page_key, can_access)
SELECT role_id, 'remaining_history', can_access
FROM role_page_access WHERE page_key = 'production_history';
