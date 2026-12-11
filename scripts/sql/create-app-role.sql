-- Creates (or updates) the runtime role eventflow_app. Run once per database/Neon branch, as the owner role.
-- Re-running it rotates the password. See docs/NEON_SETUP.md and docs/DATABASE_DESIGN.md §6.1.
--
-- Usage: run it through scripts/db/db-create-app-role.ps1. The password is read from the environment variable
-- EVENTFLOW_APP_DB_PASSWORD with psql's \getenv, so it is never part of a command line and never in this file.
-- Neon requires a strong password for SQL-created roles: use a long random one.
\set ON_ERROR_STOP on
\set QUIET on
\getenv app_role_pw EVENTFLOW_APP_DB_PASSWORD

-- If EVENTFLOW_APP_DB_PASSWORD is unset, :'app_role_pw' is left unexpanded and the statement fails (no role is created).
SELECT format('CREATE ROLE eventflow_app LOGIN PASSWORD %L', :'app_role_pw')
 WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'eventflow_app')
\gexec

SELECT format('ALTER ROLE eventflow_app WITH LOGIN PASSWORD %L', :'app_role_pw')
\gexec

\unset app_role_pw

ALTER ROLE eventflow_app NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
ALTER ROLE eventflow_app SET statement_timeout = '30s';
ALTER ROLE eventflow_app SET idle_in_transaction_session_timeout = '60s';

SELECT format('GRANT CONNECT ON DATABASE %I TO eventflow_app', current_database())
\gexec

GRANT USAGE ON SCHEMA public TO eventflow_app;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

\echo 'eventflow_app is ready. Next: run scripts/db/db-grant.ps1 after every migration.'
