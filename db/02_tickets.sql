-- Учебные заявки отдела сопровождения. Повторный запуск ничего не дублирует.

INSERT INTO tickets (
    number, title, description, application_id, version_id, status_id,
    priority, request_type, author_id, assignee_id, created_at, due_date, closed_at)
SELECT
    v.number, v.title, v.description, a.id, ver.id, s.id,
    v.priority, v.request_type, author.id, assignee.id, v.created_at, v.due_date, v.closed_at
FROM (VALUES
    ('CR-0001'::varchar, 'Падает оплата картой'::varchar,
     'В версии 4.3 приложение закрывается на экране подтверждения оплаты.'::text,
     'Мой Билайн'::varchar, '4.3.0'::varchar, 'in_progress'::varchar, 'high'::varchar, 'bug'::varchar,
     'manager'::varchar, 'developer'::varchar, timestamptz '2026-11-02 10:15+03', DATE '2026-11-20', NULL::timestamptz),
    ('CR-0002', 'Не приходит чек на электронную почту',
     'После успешной оплаты письмо с чеком не уходит абоненту.',
     'Мой Билайн', '4.3.0', 'new', 'medium', 'bug',
     'developer', NULL, timestamptz '2026-12-01 09:40+03', DATE '2026-12-20', NULL),
    ('CR-0003', 'Тёмная тема личного кабинета',
     'Добавить переключение темы в настройках профиля.',
     'Личный кабинет', '2.2.0', 'in_progress', 'medium', 'improvement',
     'manager', 'developer2', timestamptz '2026-11-18 14:00+03', DATE '2026-12-15', NULL),
    ('CR-0004', 'Отчёт по просроченным обращениям',
     'Руководителю нужен список обращений с истекшим сроком.',
     'CRM сопровождения', '1.9.0', 'new', 'low', 'feature',
     'manager', 'developer', timestamptz '2026-11-10 11:20+03', DATE '2026-12-01', NULL),
    ('CR-0005', 'Округление суммы в биллинге',
     'При списании пакета копейки округляются не в пользу абонента.',
     'Биллинг', '7.1.0', 'in_progress', 'critical', 'bug',
     'manager', 'developer2', timestamptz '2026-12-03 16:05+03', DATE '2026-12-10', NULL),
    ('CR-0006', 'Выгрузка детализации',
     'Абонент скачивает детализацию за месяц в Excel.',
     'Личный кабинет', '2.1.0', 'done', 'high', 'feature',
     'developer', 'developer', timestamptz '2026-10-12 12:00+03', DATE '2026-11-15', timestamptz '2026-11-14 18:30+03'),
    ('CR-0007', 'Медленный поиск абонента',
     'Поиск по номеру телефона в CRM занимает больше пяти секунд.',
     'CRM сопровождения', '1.8.0', 'in_progress', 'high', 'improvement',
     'manager', 'developer', timestamptz '2026-11-25 08:50+03', DATE '2026-12-05', NULL),
    ('CR-0008', 'Уведомление об окончании пакета',
     'Предупреждать абонента за день до окончания пакета минут.',
     'Мой Билайн', '4.3.0', 'new', 'medium', 'feature',
     'developer2', 'developer', timestamptz '2026-12-04 13:10+03', DATE '2026-12-28', NULL),
    ('CR-0009', 'Ошибка входа по SMS',
     'Код из SMS не принимается с первой попытки. Повтор не воспроизводится.',
     'Личный кабинет', '2.1.0', 'rejected', 'high', 'bug',
     'developer', NULL, timestamptz '2026-10-20 17:45+03', DATE '2026-11-01', timestamptz '2026-10-28 10:00+03'),
    ('CR-0010', 'Справочник тарифов',
     'Показать архивные тарифы отдельным списком.',
     'Личный кабинет', '2.2.0', 'in_progress', 'low', 'improvement',
     'manager', 'developer2', timestamptz '2026-12-02 15:25+03', DATE '2027-01-15', NULL),
    ('CR-0011', 'Журнал изменений обращения',
     'В карточке обращения нужна история, кто и когда менял статус.',
     'CRM сопровождения', '1.9.0', 'new', 'medium', 'feature',
     'manager', NULL, timestamptz '2026-12-05 11:00+03', DATE '2026-12-30', NULL),
    ('CR-0012', 'Резервная копия выгрузки биллинга',
     'Ночная выгрузка начислений должна копироваться до перезаписи файла.',
     'Биллинг', '7.0.1', 'done', 'medium', 'improvement',
     'manager', 'developer2', timestamptz '2026-11-05 09:00+03', DATE '2026-11-30', timestamptz '2026-11-29 19:10+03')
) AS v(number, title, description, app_name, version_name, status_code, priority, request_type,
       author_login, assignee_login, created_at, due_date, closed_at)
JOIN applications a ON a.name = v.app_name
JOIN statuses s ON s.code = v.status_code
JOIN users author ON author.login = v.author_login
LEFT JOIN app_versions ver ON ver.application_id = a.id AND ver.version_name = v.version_name
LEFT JOIN users assignee ON assignee.login = v.assignee_login
WHERE NOT EXISTS (SELECT 1 FROM tickets);
