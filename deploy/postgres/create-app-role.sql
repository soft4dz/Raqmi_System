-- deploy/postgres/create-app-role.sql
--
-- Creates a dedicated, least-privilege PostgreSQL role for the running API to
-- connect as (the value meant for RAQMI_POSTGRES__USER / RAQMI_POSTGRES__PASSWORD
-- in production). It is NOT a superuser and cannot create, alter or drop schemas,
-- tables or the database itself.
--
-- The role used to run this script, and to run EF Core migrations
-- (`dotnet ef database update`, see docs/postgresql.md), stays a SEPARATE,
-- more privileged account - typically the same Postgres admin/bootstrap user
-- created by docker-compose.prod.yml's POSTGRES_USER/POSTGRES_PASSWORD. Never
-- point RAQMI_POSTGRES__USER at that admin account in production; point it at
-- the role created here instead, once its password has been set for real.
--
-- Idempotent: safe to run more than once. Re-running it will NOT reset the
-- password of an already-existing role (see the DO block below), so it will
-- not clobber a real password with the placeholder on a second run.
--
-- Run this AFTER the schema exists (i.e. after `dotnet ef database update` has
-- created the security/audit/organization/exploitation/finance/settings/
-- accounting/budgeting/tariffs/lodging/approvals/reporting/inventory/
-- purchasing/kitchen/crm/housekeeping/hr/kpi/fiscalite schemas and tables - see
-- docs/deployment.md), and before the API's first startup. While
-- connected to the target application database (not "postgres"):
--
-- The list of schemas below MUST match what the migrations create: a schema
-- missing here is a schema whose tables answer "permission denied" to the API
-- and are silently absent from every pg_dump run as raqmi_app (that happened to
-- crm, housekeeping, hr and kpi - 25 tables out of 104 - while /health/database
-- kept answering "healthy"). tests/RaqmiSystem.Tests/Postgres/
-- PostgresSchemaGrantTests.cs compares this file with the migrated database and
-- fails as soon as a migration adds a schema that is not granted in all five
-- blocks below. Extend every block when you add a schema.
--
--   psql -h <host> -U <admin-user> -d raqmi_system \
--        -v app_password='<a-long-random-value>' \
--        -f deploy/postgres/create-app-role.sql
--
-- =============================================================================
-- REQUIRED: pass the real password via -v app_password=... as shown above.
--
--   There is no default or placeholder password baked into this script on
--   purpose: if you run it without -v app_password=..., it aborts instead of
--   silently creating raqmi_app with a known, source-controlled password.
--   Store the real value only in the environment / secret store that
--   provides RAQMI_POSTGRES__PASSWORD - never in this file or in Git.
-- =============================================================================

-- Fail fast on any error, regardless of how the caller invoked psql.
\set ON_ERROR_STOP on

\if :{?app_password}
\else
    \warn 'create-app-role.sql: the app_password psql variable is not set. Re-run with -v app_password=''<a-long-random-value>''.'
    -- \quit alone would exit 0 and callers checking the exit code would think
    -- the role was provisioned; raise a real error so ON_ERROR_STOP makes
    -- psql exit non-zero instead.
    DO $abort$ BEGIN RAISE EXCEPTION 'app_password psql variable is not set'; END $abort$;
\endif

-- psql variables are NOT interpolated inside dollar-quoted DO $$ ... $$ bodies,
-- so the CREATE ROLE statement is built outside any dollar quoting and executed
-- via \gexec. format(%L) safely quotes the password; the WHERE clause keeps the
-- script idempotent (zero rows selected => \gexec executes nothing).
SELECT format('CREATE ROLE raqmi_app LOGIN PASSWORD %L', :'app_password')
WHERE NOT EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'raqmi_app')
\gexec

-- Schema-level access. USAGE only - no CREATE, so raqmi_app cannot add, alter
-- or drop tables/objects inside these schemas.
GRANT USAGE ON SCHEMA security TO raqmi_app;
GRANT USAGE ON SCHEMA audit TO raqmi_app;
GRANT USAGE ON SCHEMA organization TO raqmi_app;
GRANT USAGE ON SCHEMA exploitation TO raqmi_app;
GRANT USAGE ON SCHEMA finance TO raqmi_app;
GRANT USAGE ON SCHEMA settings TO raqmi_app;
GRANT USAGE ON SCHEMA accounting TO raqmi_app;
GRANT USAGE ON SCHEMA budgeting TO raqmi_app;
GRANT USAGE ON SCHEMA tariffs TO raqmi_app;
GRANT USAGE ON SCHEMA lodging TO raqmi_app;
GRANT USAGE ON SCHEMA approvals TO raqmi_app;
GRANT USAGE ON SCHEMA reporting TO raqmi_app;
GRANT USAGE ON SCHEMA inventory TO raqmi_app;
GRANT USAGE ON SCHEMA purchasing TO raqmi_app;
GRANT USAGE ON SCHEMA kitchen TO raqmi_app;
GRANT USAGE ON SCHEMA crm TO raqmi_app;
GRANT USAGE ON SCHEMA housekeeping TO raqmi_app;
GRANT USAGE ON SCHEMA documents TO raqmi_app;
GRANT USAGE ON SCHEMA catalog TO raqmi_app;
GRANT USAGE ON SCHEMA hr TO raqmi_app;
GRANT USAGE ON SCHEMA kpi TO raqmi_app;
GRANT USAGE ON SCHEMA fiscalite TO raqmi_app;
GRANT USAGE ON SCHEMA pos TO raqmi_app;
GRANT USAGE ON SCHEMA technical_maintenance TO raqmi_app;
GRANT USAGE ON SCHEMA control TO raqmi_app;
GRANT USAGE ON SCHEMA marina TO raqmi_app;
GRANT USAGE ON SCHEMA compliance TO raqmi_app;
GRANT USAGE ON SCHEMA timeclock TO raqmi_app;
GRANT USAGE ON SCHEMA assets TO raqmi_app;
GRANT USAGE ON SCHEMA integration TO raqmi_app;
GRANT USAGE ON SCHEMA messaging TO raqmi_app;
GRANT USAGE ON SCHEMA workspace TO raqmi_app;

-- Row-level CRUD on every table that exists today in each schema.
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA security TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA audit TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA organization TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA exploitation TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA finance TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA settings TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA accounting TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA budgeting TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA tariffs TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA lodging TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA approvals TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA reporting TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA inventory TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA purchasing TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA kitchen TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA crm TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA housekeeping TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA documents TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA catalog TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA hr TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA kpi TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA fiscalite TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA pos TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA technical_maintenance TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA control TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA marina TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA compliance TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA timeclock TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA assets TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA integration TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA messaging TO raqmi_app;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA workspace TO raqmi_app;

-- EF Core's migrations history table lives at public."__EFMigrationsHistory"
-- (HasDefaultSchema("raqmi") does not move it). raqmi_app never writes it, but
-- pg_dump run as raqmi_app (deploy/onpremise/backup-raqmi.ps1) must be able to
-- read every table in the database or the whole dump aborts with "permission
-- denied" - and a backup missing this table could not be restored and then
-- migrated forward. Requires the migrations to have been applied first (the
-- documented install order guarantees that).
GRANT SELECT ON TABLE public."__EFMigrationsHistory" TO raqmi_app;

-- Sequences: the current schema uses uuid primary keys (gen_random_uuid()), not
-- serial/identity columns, so there are none today. Granted anyway so a future
-- EF Core migration that adds an identity/serial column does not silently break
-- inserts for this role.
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA security TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA audit TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA organization TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA exploitation TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA finance TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA settings TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA accounting TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA budgeting TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA tariffs TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA lodging TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA approvals TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA reporting TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA inventory TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA purchasing TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA kitchen TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA crm TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA housekeeping TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA documents TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA catalog TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA hr TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA kpi TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA fiscalite TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA pos TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA technical_maintenance TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA control TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA marina TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA compliance TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA timeclock TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA assets TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA integration TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA messaging TO raqmi_app;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA workspace TO raqmi_app;

-- Default privileges: apply the same grants automatically to tables/sequences
-- created AFTER this point, so future `dotnet ef database update` runs do not
-- need a manual re-grant for raqmi_app to keep working.
--
-- IMPORTANT: "ALTER DEFAULT PRIVILEGES" only affects objects later created BY
-- THE ROLE RUNNING THIS BLOCK (the current role, since no "FOR ROLE ..." clause
-- is given below). Run this script as the same admin/migration role that will
-- actually execute future EF Core migrations. If migrations run under a
-- different role, either re-run this block (just the ALTER DEFAULT PRIVILEGES
-- statements) as that role, or add an explicit "FOR ROLE <that_role>" clause.
ALTER DEFAULT PRIVILEGES IN SCHEMA security
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA audit
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA organization
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA exploitation
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA finance
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA settings
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA accounting
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA budgeting
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA tariffs
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA lodging
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA approvals
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA reporting
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA inventory
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA purchasing
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA kitchen
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA crm
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA housekeeping
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA documents
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA catalog
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA hr
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA kpi
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA fiscalite
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA pos
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA technical_maintenance
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA control
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA marina
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA compliance
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA timeclock
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA assets
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA integration
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA messaging
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA workspace
    GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO raqmi_app;

ALTER DEFAULT PRIVILEGES IN SCHEMA security
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA audit
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA organization
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA exploitation
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA finance
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA settings
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA accounting
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA budgeting
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA tariffs
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA lodging
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA approvals
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA reporting
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA inventory
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA purchasing
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA kitchen
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA crm
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA housekeeping
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA documents
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA catalog
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA hr
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA kpi
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA fiscalite
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA pos
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA technical_maintenance
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA control
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA marina
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA compliance
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA timeclock
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA assets
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA integration
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA messaging
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;
ALTER DEFAULT PRIVILEGES IN SCHEMA workspace
    GRANT USAGE, SELECT ON SEQUENCES TO raqmi_app;

-- Deliberately NOT granted, by design:
--   * CREATE on any schema or on the database - raqmi_app cannot create or
--     drop tables/indexes/schemas. Migrations must run as the admin role.
--   * SUPERUSER, CREATEDB, CREATEROLE, REPLICATION - none of them.
--   * ALL PRIVILEGES / ownership of any object.
-- If a future migration truly needs raqmi_app to have more than CRUD, revisit
-- this script deliberately rather than widening it ad hoc in production.
