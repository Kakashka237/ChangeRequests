-- Справочники. Пользователи добавляются приложением: пароль хранится только как хеш.

INSERT INTO roles (code, name) VALUES
    ('developer', 'Разработчик'),
    ('manager', 'Руководитель'),
    ('administrator', 'Администратор')
ON CONFLICT (code) DO NOTHING;

INSERT INTO statuses (code, name, is_closed) VALUES
    ('new', 'Новая', false),
    ('in_progress', 'В работе', false),
    ('done', 'Выполнена', true),
    ('rejected', 'Отклонена', true)
ON CONFLICT (code) DO NOTHING;

INSERT INTO applications (name, description) VALUES
    ('Мой Билайн', 'Мобильное приложение абонента'),
    ('Личный кабинет', 'Веб-кабинет абонента'),
    ('CRM сопровождения', 'Учёт обращений службы сопровождения'),
    ('Биллинг', 'Тарификация и начисления')
ON CONFLICT (name) DO NOTHING;

INSERT INTO app_versions (application_id, version_name, released_on)
SELECT a.id, v.version_name, v.released_on
FROM (VALUES
    ('Мой Билайн', '4.2.0', DATE '2026-09-01'),
    ('Мой Билайн', '4.3.0', DATE '2026-11-01'),
    ('Личный кабинет', '2.1.0', DATE '2026-08-15'),
    ('Личный кабинет', '2.2.0', NULL),
    ('CRM сопровождения', '1.8.0', DATE '2026-07-01'),
    ('CRM сопровождения', '1.9.0', NULL),
    ('Биллинг', '7.0.1', DATE '2026-10-01'),
    ('Биллинг', '7.1.0', NULL)
) AS v(app_name, version_name, released_on)
JOIN applications a ON a.name = v.app_name
ON CONFLICT (application_id, version_name) DO NOTHING;
