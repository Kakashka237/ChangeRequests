-- База сервиса учёта заявок на доработку ПО (локальный PostgreSQL).

CREATE SEQUENCE IF NOT EXISTS ticket_number_seq START 1;

CREATE TABLE IF NOT EXISTS schema_migrations (
    id serial PRIMARY KEY,
    file_name varchar(128) NOT NULL UNIQUE,
    applied_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS roles (
    id smallserial PRIMARY KEY,
    code varchar(32) NOT NULL UNIQUE,
    name varchar(64) NOT NULL
);

CREATE TABLE IF NOT EXISTS users (
    id serial PRIMARY KEY,
    login varchar(64) NOT NULL UNIQUE,
    password_hash varchar(200) NOT NULL,
    last_name varchar(64) NOT NULL,
    first_name varchar(64) NOT NULL,
    role_id smallint NOT NULL REFERENCES roles(id),
    is_active boolean NOT NULL DEFAULT true,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS applications (
    id serial PRIMARY KEY,
    name varchar(128) NOT NULL UNIQUE,
    description text NOT NULL
);

CREATE TABLE IF NOT EXISTS app_versions (
    id serial PRIMARY KEY,
    application_id int NOT NULL REFERENCES applications(id),
    version_name varchar(32) NOT NULL,
    released_on date,
    UNIQUE (application_id, version_name)
);

CREATE TABLE IF NOT EXISTS statuses (
    id smallserial PRIMARY KEY,
    code varchar(32) NOT NULL UNIQUE,
    name varchar(64) NOT NULL,
    is_closed boolean NOT NULL DEFAULT false
);

CREATE TABLE IF NOT EXISTS tickets (
    id serial PRIMARY KEY,
    number varchar(16) NOT NULL UNIQUE,
    title varchar(200) NOT NULL,
    description text NOT NULL,
    application_id int NOT NULL REFERENCES applications(id),
    version_id int REFERENCES app_versions(id),
    status_id smallint NOT NULL REFERENCES statuses(id),
    priority varchar(16) NOT NULL CHECK (priority IN ('low', 'medium', 'high', 'critical')),
    request_type varchar(16) NOT NULL CHECK (request_type IN ('bug', 'improvement', 'feature')),
    author_id int NOT NULL REFERENCES users(id),
    assignee_id int REFERENCES users(id),
    created_at timestamptz NOT NULL DEFAULT now(),
    due_date date,
    closed_at timestamptz
);

CREATE TABLE IF NOT EXISTS action_log (
    id bigserial PRIMARY KEY,
    user_id int REFERENCES users(id),
    action_name varchar(64) NOT NULL,
    entity_name varchar(64) NOT NULL,
    entity_id int,
    details text,
    created_at timestamptz NOT NULL DEFAULT now()
);

CREATE TABLE IF NOT EXISTS notifications (
    id bigserial PRIMARY KEY,
    user_id int NOT NULL REFERENCES users(id),
    ticket_id int REFERENCES tickets(id),
    message text NOT NULL,
    is_read boolean NOT NULL DEFAULT false,
    created_at timestamptz NOT NULL DEFAULT now()
);
