-- deploy/postgres/remap-decoupage-migrations.sql
--
-- Renames, in the EF Core migration history, the twelve migrations of the
-- September module branch (feat/appels-offres-materiels-et-systeme-design,
-- commit 6a4adb8) to the identifiers they carry since the split of December
-- 2026 (docs/reorganisation/13-decoupage-appels-offres.md).
--
-- WHY. The split replayed those migrations lot by lot and re-timestamped them
-- after 20261208120000: 20260909201042_OperationsV1 became
-- 20261209000100_OperationsV1, and so on. Their Up/Down bodies are identical
-- line for line; only the identifier changed. A database that applied the old
-- identifiers would see the new ones as pending, and `dotnet ef database
-- update` would stop on the first CREATE of a table that already exists.
-- Renaming the history rows makes EF see those migrations as applied; it then
-- applies only what the September branch never had (20261208100000_CreditNotes
-- and the data-only 20261208120000_RatePlansEnumBackfill), which touch no table
-- of the twelve migrations.
--
-- Idempotent and harmless elsewhere: a database that never applied the old
-- identifiers is left unchanged. It stops with an error, changing nothing, if a
-- migration is recorded under BOTH identifiers (manual review needed).
--
-- Run BEFORE `dotnet ef database update`, as the migration (admin) account,
-- connected to the application database. update-server.ps1 does it for you:
--
--   psql -h <host> -U <admin-user> -d raqmi_system -v ON_ERROR_STOP=1 \
--        -f deploy/postgres/remap-decoupage-migrations.sql

DO $remap$
DECLARE
    renamed integer;
BEGIN
    IF to_regclass('public."__EFMigrationsHistory"') IS NULL THEN
        RAISE NOTICE 'No EF migration history: nothing to rename.';
        RETURN;
    END IF;

    CREATE TEMP TABLE decoupage_migration_map (old_id text PRIMARY KEY, new_id text NOT NULL) ON COMMIT DROP;

    INSERT INTO decoupage_migration_map (old_id, new_id) VALUES
        ('20260909201042_OperationsV1',            '20261209000100_OperationsV1'),
        ('20260909205052_PosSettlement',           '20261209000200_PosSettlement'),
        ('20260909223606_AutonomousModules',       '20261209000300_AutonomousModules'),
        ('20260910200655_AutonomousRegisters',     '20261209000400_AutonomousRegisters'),
        ('20260910204459_AccountingFeed',          '20261209000500_AccountingFeed'),
        ('20260910211905_HotelCompliance',         '20261209000600_HotelCompliance'),
        ('20260910214245_CustomerComplaints',      '20261209000700_CustomerComplaints'),
        ('20260911081712_GedDocumentLibrary',      '20261209000800_GedDocumentLibrary'),
        ('20260911084742_AlertsAndNotifications',  '20261209000900_AlertsAndNotifications'),
        ('20260911120057_AuditLogUtcInstant',      '20261209001000_AuditLogUtcInstant'),
        ('20260911122744_SupplierInvoices',        '20261209001100_SupplierInvoices'),
        ('20260912211221_TendersAndDevices',       '20261209001200_TendersAndDevices');

    IF EXISTS (
        SELECT 1
        FROM decoupage_migration_map map
        JOIN public."__EFMigrationsHistory" old_row ON old_row."MigrationId" = map.old_id
        JOIN public."__EFMigrationsHistory" new_row ON new_row."MigrationId" = map.new_id)
    THEN
        RAISE EXCEPTION 'A migration is recorded under both its September and its December identifier: '
            'review public."__EFMigrationsHistory" by hand before updating.';
    END IF;

    UPDATE public."__EFMigrationsHistory" AS history
    SET "MigrationId" = map.new_id
    FROM decoupage_migration_map map
    WHERE history."MigrationId" = map.old_id;

    GET DIAGNOSTICS renamed = ROW_COUNT;
    RAISE NOTICE 'September module migrations renamed in the EF history: %', renamed;
END
$remap$;
