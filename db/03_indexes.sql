-- Индексы под фильтрацию заявок и дополнительные строки для замера плана запроса.

CREATE INDEX IF NOT EXISTS ix_tickets_status ON tickets (status_id);
CREATE INDEX IF NOT EXISTS ix_tickets_assignee ON tickets (assignee_id);
CREATE INDEX IF NOT EXISTS ix_tickets_due ON tickets (due_date);
CREATE INDEX IF NOT EXISTS ix_tickets_application ON tickets (application_id);
CREATE INDEX IF NOT EXISTS ix_tickets_created ON tickets (created_at);
CREATE INDEX IF NOT EXISTS ix_action_log_created ON action_log (created_at);
CREATE INDEX IF NOT EXISTS ix_notifications_user ON notifications (user_id, is_read);

INSERT INTO tickets (
    number, title, description, application_id, version_id, status_id,
    priority, request_type, author_id, assignee_id, created_at, due_date)
SELECT
    'CR-' || lpad((1000 + g)::text, 4, '0'),
    'Нагрузочная заявка ' || g,
    'Служебная строка для измерения плана выполнения запроса.',
    (g % 4) + 1,
    NULL,
    (SELECT id FROM statuses WHERE code = CASE WHEN g % 20 = 0 THEN 'new' ELSE 'done' END),
    'low',
    'improvement',
    (SELECT id FROM users WHERE login = 'manager'),
    (SELECT id FROM users WHERE login = 'developer'),
    now() - (g || ' hours')::interval,
    CURRENT_DATE - (g % 30)
FROM generate_series(1, 4000) AS g
WHERE NOT EXISTS (SELECT 1 FROM tickets WHERE number = 'CR-1001');

ANALYZE tickets;
ANALYZE action_log;
