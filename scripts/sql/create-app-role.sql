-- Creates (or updates) the runtime role eventflow_app. Run once per database/Neon branch, as the owner role.
-- Re-running it rotates the password. See docs/NEON_SETUP.md and docs/DATABASE_DESIGN.md §6.1.
--
-- Usage: run it through scripts/db/db-create-app-role.ps1. The password is read from the environment variable
-- EVENTFLOW_APP_DB_PASSWORD with psql's \getenv, so it is never part of a command line and never in this file.
-- Neon requires a strong password for SQL-created roles: use a long random one.
\set ON_ERROR_STOP on
\set QUIET on
\getenv app_role_pw EVENTFLOW_APP_DB_PASSWORD

-- This script must work as a NON-superuser database owner (Neon's neondb_owner has CREATEROLE and CREATEDB, but not
-- SUPERUSER). Such a role may not even mention SUPERUSER, REPLICATION or BYPASSRLS, so those attributes are never
-- set here: a new role is NOSUPERUSER, NOREPLICATION and NOBYPASSRLS by default, and the check below proves it.
-- On PostgreSQL 16+ the creating role gets ADMIN OPTION on the new role, which allows the password change and the
-- ALTER ROLE ... SET lines on later runs.

SELECT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'eventflow_app') AS app_role_exists
\gset

-- If EVENTFLOW_APP_DB_PASSWORD is unset, :'app_role_pw' is left unexpanded and the statement fails (nothing changes).
\if :app_role_exists
SELECT format('ALTER ROLE eventflow_app WITH LOGIN PASSWORD %L', :'app_role_pw')
\gexec
\else
SELECT format('CREATE ROLE eventflow_app LOGIN NOCREATEDB NOCREATEROLE PASSWORD %L', :'app_role_pw')
\gexec
\endif

\unset app_role_pw

-- The runtime role must never have elevated attributes. Fixing them needs an administrator, so only report it.
DO $$
BEGIN
  IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'eventflow_app'
             AND (rolsuper OR rolcreaterole OR rolcreatedb OR rolreplication OR rolbypassrls)) THEN
    RAISE EXCEPTION 'eventflow_app has an elevated attribute (SUPERUSER, CREATEROLE, CREATEDB, REPLICATION or BYPASSRLS). Drop the role or ask an administrator to remove the attribute, then run this script again.';
  END IF;
END
$$;

ALTER ROLE eventflow_app SET statement_timeout = '30s';
ALTER ROLE eventflow_app SET idle_in_transaction_session_timeout = '60s';

SELECT format('GRANT CONNECT ON DATABASE %I TO eventflow_app', current_database())
\gexec

GRANT USAGE ON SCHEMA public TO eventflow_app;
REVOKE CREATE ON SCHEMA public FROM PUBLIC;

\echo 'eventflow_app is ready. Next: run scripts/db/db-grant.ps1 after every migration.'
