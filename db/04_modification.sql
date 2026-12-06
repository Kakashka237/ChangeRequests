-- Доработка по запросу отдела сопровождения:
-- новые статусы, категория, трудоёмкость, отчёт по срокам.

INSERT INTO statuses (code, name, is_closed) VALUES
    ('review', 'На проверке', false),
    ('postponed', 'Отложена', false)
ON CONFLICT (code) DO NOTHING;

ALTER TABLE tickets ADD COLUMN IF NOT EXISTS category varchar(32);
ALTER TABLE tickets ADD COLUMN IF NOT EXISTS estimated_hours numeric(6,1);
ALTER TABLE tickets ADD COLUMN IF NOT EXISTS spent_hours numeric(6,1);

DO $$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'tickets_category_chk') THEN
        ALTER TABLE tickets ADD CONSTRAINT tickets_category_chk
        CHECK (category IS NULL OR category IN ('interface', 'api', 'database', 'performance', 'security'));
    END IF;
END $$;

UPDATE tickets SET status_id = (SELECT id FROM statuses WHERE code = 'review') WHERE number = 'CR-0003';
UPDATE tickets SET status_id = (SELECT id FROM statuses WHERE code = 'postponed') WHERE number = 'CR-0004';

UPDATE tickets SET category = 'api', estimated_hours = 16, spent_hours = 6 WHERE number = 'CR-0001';
UPDATE tickets SET category = 'api', estimated_hours = 4 WHERE number = 'CR-0002';
UPDATE tickets SET category = 'interface', estimated_hours = 12, spent_hours = 5 WHERE number = 'CR-0003';
UPDATE tickets SET category = 'database', estimated_hours = 20, spent_hours = 2 WHERE number = 'CR-0004';
UPDATE tickets SET category = 'database', estimated_hours = 8, spent_hours = 3 WHERE number = 'CR-0005';
UPDATE tickets SET category = 'interface', estimated_hours = 10, spent_hours = 10 WHERE number = 'CR-0006';
UPDATE tickets SET category = 'performance', estimated_hours = 14, spent_hours = 7 WHERE number = 'CR-0007';
UPDATE tickets SET category = 'api', estimated_hours = 6 WHERE number = 'CR-0008';
UPDATE tickets SET category = 'security', estimated_hours = 5, spent_hours = 2 WHERE number = 'CR-0009';
UPDATE tickets SET category = 'interface', estimated_hours = 8, spent_hours = 1 WHERE number = 'CR-0010';
UPDATE tickets SET category = 'database', estimated_hours = 12 WHERE number = 'CR-0011';
UPDATE tickets SET category = 'security', estimated_hours = 6, spent_hours = 6 WHERE number = 'CR-0012';

CREATE OR REPLACE VIEW v_deadline_report AS
SELECT
    t.id,
    t.number,
    t.title,
    a.name AS application_name,
    s.name AS status_name,
    s.is_closed,
    t.due_date,
    CASE
        WHEN t.due_date IS NULL THEN NULL
        WHEN s.is_closed THEN (t.due_date - t.closed_at::date)
        ELSE (t.due_date - CURRENT_DATE)
    END AS days_left,
    (s.is_closed = false AND t.due_date < CURRENT_DATE) AS is_overdue,
    CASE WHEN u.id IS NULL THEN NULL ELSE u.last_name || ' ' || u.first_name END AS assignee_name,
    t.category,
    t.estimated_hours,
    t.spent_hours
FROM tickets t
JOIN applications a ON a.id = t.application_id
JOIN statuses s ON s.id = t.status_id
LEFT JOIN users u ON u.id = t.assignee_id
WHERE t.title NOT LIKE 'Нагрузочная заявка%';
