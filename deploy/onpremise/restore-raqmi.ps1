# deploy/onpremise/restore-raqmi.ps1
#
# Restores a Raqmi System backup into the live database of the on-premise
# pilot server (Windows, native PostgreSQL, no Docker). Counterpart of
# backup-raqmi.ps1; the Docker/VPS counterpart is deploy/backup/pg-restore.sh.
#
# =============================================================================
# PREREQUISITE: run MANUALLY, in an ELEVATED PowerShell console. It disables,
# stops and restarts the "Raqmi System API" / "Raqmi System Backup" scheduled
# tasks, which needs Administrator rights.
# =============================================================================
#
# Backup format it accepts - EXACTLY what the server produces, nothing else:
#   * backup-raqmi.ps1 (daily task) and the API's on-demand backup
#     (BackupService.TriggerBackupAsync) both run
#       pg_dump -Fc --no-owner --no-privileges
#     and write raqmi_<database>_<yyyyMMdd_HHmmss>.dump under
#     RAQMI_BACKUP_DIR\{daily,weekly,monthly} (BackupPolicy.BuildFileName).
#   * Custom format = a "PGDMP" binary archive, compressed by pg_dump itself.
#     No extra encryption or compression layer exists. It is checked here by
#     its magic bytes AND by reading its table of contents (pg_restore --list).
#   * The gzip'ed plain SQL files of deploy/backup/pg-backup.sh (*.sql.gz,
#     Docker/VPS only) are refused with a pointer to pg-restore.sh.
#   * Because the dump carries no owner and no privilege, the restored objects
#     belong to the admin account that restores them (as after install, where
#     migrations run as admin) and the raqmi_app grants are re-applied from
#     deploy/postgres/create-app-role.sql - same order as install-server.ps1.
#
# What it does, in order (the live database is NOT touched before step 7):
#   1. Pre-checks with no side effect: elevation, config file, PostgreSQL
#      tools, backup file (exists, non-empty, custom-format magic, readable
#      TOC), admin connection, create-app-role.sql present.
#   2. Confirmation: type the database name (skipped with -Force).
#   3. Disables then stops the "Raqmi System API" task (and kills a leftover
#      RaqmiSystem.Api.exe) and disables "Raqmi System Backup", so nothing
#      writes to the database or dumps it while it is being replaced.
#   4. Safety dump of the CURRENT database (same pg_dump options, as admin)
#      into RAQMI_BACKUP_DIR\pre-restore\ - never pruned by the retention.
#   5. Restores the chosen backup into a NEW scratch database
#      <db>_restore_<timestamp> (pg_restore --single-transaction
#      --exit-on-error): a failed restore leaves the live database intact.
#   6. Verifies the scratch database: number of tables restored equals the
#      number of TABLE DATA entries in the archive, EF migrations history
#      present, schema set compatible with create-app-role.sql.
#   7. Swap: renames the live database to <db>_before_restore_<timestamp>
#      (kept, unless -DropPreviousDatabase) and the scratch one to <db>.
#   8. Re-applies create-app-role.sql (GRANTs + default privileges, which
#      --no-privileges dumps never carry), then checks that raqmi_app can
#      SELECT every table and can log in with the configured password.
#   9. Re-enables both tasks, starts the API, polls /health and
#      /health/database.
#  10. Prints a recap: restored file, safety dump, kept previous database,
#      migration level of the restored data, rollback commands.
# A transcript is written to <install-root>\logs\restore_<timestamp>.log.
#
# Configuration: the same protected file every other on-premise script reads
# (<install-root>\config\raqmi.env.ps1, written by install-server.ps1):
#   RAQMI_POSTGRES__HOST / __PORT / __DATABASE  target server and database
#   RAQMI_POSTGRES__PASSWORD                    raqmi_app password (grants + login check)
#   RAQMI_PG_BIN                                psql.exe / pg_dump.exe / pg_restore.exe
#   RAQMI_BACKUP_DIR                            where pre-restore\ is created
#   RAQMI_API_PORT                              health check port
# The PostgreSQL ADMIN password is not in that file (by design): it is asked
# interactively, or read from the RAQMI_POSTGRES_ADMIN_PASSWORD environment
# variable when set (same name as in the Docker .env) - never a parameter.
#
# Restoring a backup OLDER than the installed version (rollback of an update):
# schemas granted by create-app-role.sql but absent from the backup are
# skipped (warning) instead of failing the GRANT; the matching API binaries
# must then be reinstalled (update-server.ps1 keeps them in api.previous).
# A backup NEWER than create-app-role.sql (schemas it does not grant) is
# refused before the swap: raqmi_app would not see those tables.
#
# Examples:
#   powershell -NoProfile -ExecutionPolicy Bypass -File C:\RaqmiSystem\scripts\restore-raqmi.ps1 `
#     -BackupFile C:\RaqmiSystem\backups\daily\raqmi_raqmi_system_20261207_033000.dump
#   # a bare file name is looked up in daily, weekly, monthly, pre-update, pre-restore:
#   ... restore-raqmi.ps1 -BackupFile raqmi_raqmi_system_20261207_033000.dump

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$BackupFile,
    [string]$EnvFile = '',
    [string]$InstallDir = '',
    [string]$PgAdminUser = 'postgres',
    [string]$AppRoleSql = '',
    [switch]$Force,
    [switch]$DropPreviousDatabase
)

$ErrorActionPreference = 'Stop'

$ApiTaskName = 'Raqmi System API'
$BackupTaskName = 'Raqmi System Backup'

function Write-RestoreLog {
    param([Parameter(Mandatory = $true)][string]$Message, [string]$Color = '')
    if ($Color) { Write-Host ('[restore-raqmi] ' + $Message) -ForegroundColor $Color }
    else { Write-Host ('[restore-raqmi] ' + $Message) }
}

function Assert-LastExitCode {
    param([Parameter(Mandatory = $true)][string]$Step)
    if ($LASTEXITCODE -ne 0) {
        throw "Step failed (exit code ${LASTEXITCODE}): $Step"
    }
}

function ConvertTo-PlainText {
    param([Parameter(Mandatory = $true)][securestring]$Secure)
    $bstr = [System.Runtime.InteropServices.Marshal]::SecureStringToBSTR($Secure)
    try { return [System.Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [System.Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
}

# --- 0. Elevation -----------------------------------------------------------

$identity = [System.Security.Principal.WindowsIdentity]::GetCurrent()
$principal = New-Object System.Security.Principal.WindowsPrincipal($identity)
if (-not $principal.IsInRole([System.Security.Principal.WindowsBuiltInRole]::Administrator)) {
    Write-RestoreLog 'ERROR: this script must run in an elevated PowerShell console (Run as Administrator).' 'Red'
    exit 1
}

# --- 1. Configuration -------------------------------------------------------
# Run from <install-root>\scripts (normal case) the install root is the parent
# directory; run from a repository clone (deploy\onpremise) it is not, so fall
# back to the installer's default C:\RaqmiSystem.

if ([string]::IsNullOrWhiteSpace($InstallDir)) {
    $candidate = Split-Path -Parent $PSScriptRoot
    if (Test-Path (Join-Path $candidate 'config\raqmi.env.ps1')) { $InstallDir = $candidate }
    else { $InstallDir = 'C:\RaqmiSystem' }
}
if ([string]::IsNullOrWhiteSpace($EnvFile)) {
    if (-not [string]::IsNullOrWhiteSpace($env:RAQMI_ENV_FILE)) { $EnvFile = $env:RAQMI_ENV_FILE }
    else { $EnvFile = Join-Path $InstallDir 'config\raqmi.env.ps1' }
}
if (-not (Test-Path $EnvFile)) {
    Write-RestoreLog "ERROR: environment file not found: $EnvFile (pass -EnvFile or -InstallDir)." 'Red'
    exit 1
}

. $EnvFile

$missing = @()
foreach ($name in @('RAQMI_POSTGRES__DATABASE', 'RAQMI_POSTGRES__PASSWORD', 'RAQMI_PG_BIN', 'RAQMI_BACKUP_DIR')) {
    if ([string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable($name))) { $missing += $name }
}
if ($missing.Count -gt 0) {
    Write-RestoreLog ('ERROR: missing variables in {0}: {1}' -f $EnvFile, ($missing -join ', ')) 'Red'
    exit 1
}

$pgHost = $env:RAQMI_POSTGRES__HOST
if ([string]::IsNullOrWhiteSpace($pgHost)) { $pgHost = 'localhost' }
$pgPort = $env:RAQMI_POSTGRES__PORT
if ([string]::IsNullOrWhiteSpace($pgPort)) { $pgPort = '5432' }
$database = $env:RAQMI_POSTGRES__DATABASE
$appUser = $env:RAQMI_POSTGRES__USER
if ([string]::IsNullOrWhiteSpace($appUser)) { $appUser = 'raqmi_app' }
$appPassword = $env:RAQMI_POSTGRES__PASSWORD
$backupRoot = $env:RAQMI_BACKUP_DIR
$apiPort = $env:RAQMI_API_PORT
if ([string]::IsNullOrWhiteSpace($apiPort)) { $apiPort = '5180' }

# Database names are spliced into SQL below (CREATE/ALTER/DROP DATABASE take
# no bind parameter): accept the unquoted lower-case identifiers install-server
# creates (CREATE DATABASE raqmi_system;), so no quoting is ever needed.
if ($database -cnotmatch '^[a-z_][a-z0-9_]*$') {
    Write-RestoreLog "ERROR: unexpected database name '$database' (lower-case letters, digits and _ only)." 'Red'
    exit 1
}

$psql = Join-Path $env:RAQMI_PG_BIN 'psql.exe'
$pgDump = Join-Path $env:RAQMI_PG_BIN 'pg_dump.exe'
$pgRestore = Join-Path $env:RAQMI_PG_BIN 'pg_restore.exe'
foreach ($tool in @($psql, $pgDump, $pgRestore)) {
    if (-not (Test-Path $tool)) {
        Write-RestoreLog "ERROR: PostgreSQL tool not found: $tool (check RAQMI_PG_BIN)." 'Red'
        exit 1
    }
}

# create-app-role.sql: copied next to this script by install-server.ps1 /
# update-server.ps1; in a repository clone it lives in deploy\postgres.
if ([string]::IsNullOrWhiteSpace($AppRoleSql)) {
    $AppRoleSql = Join-Path $PSScriptRoot 'create-app-role.sql'
    if (-not (Test-Path $AppRoleSql)) {
        $AppRoleSql = Join-Path $PSScriptRoot '..\postgres\create-app-role.sql'
    }
}
if (-not (Test-Path $AppRoleSql)) {
    Write-RestoreLog 'ERROR: create-app-role.sql not found next to this script nor in ..\postgres. Pass -AppRoleSql.' 'Red'
    exit 1
}
$AppRoleSql = (Resolve-Path $AppRoleSql).Path

# --- 2. Backup file checks --------------------------------------------------

$resolvedBackup = $null
if (Test-Path -LiteralPath $BackupFile -PathType Leaf) {
    $resolvedBackup = (Resolve-Path -LiteralPath $BackupFile).Path
}
elseif (-not [System.IO.Path]::IsPathRooted($BackupFile)) {
    foreach ($tier in @('daily', 'weekly', 'monthly', 'pre-update', 'pre-restore')) {
        $candidate = Join-Path (Join-Path $backupRoot $tier) $BackupFile
        if (Test-Path -LiteralPath $candidate -PathType Leaf) { $resolvedBackup = $candidate; break }
    }
}
if ($null -eq $resolvedBackup) {
    Write-RestoreLog "ERROR: backup file not found: $BackupFile" 'Red'
    exit 1
}

$backupItem = Get-Item -LiteralPath $resolvedBackup
if ($backupItem.Length -le 0) {
    Write-RestoreLog "ERROR: backup file is empty: $resolvedBackup" 'Red'
    exit 1
}
if ($backupItem.Name -like '*.part') {
    Write-RestoreLog "ERROR: '$($backupItem.Name)' is a PARTIAL dump left by a failed backup, never a valid one." 'Red'
    exit 1
}

$header = New-Object byte[] 5
$stream = [System.IO.File]::OpenRead($resolvedBackup)
try { $read = $stream.Read($header, 0, 5) } finally { $stream.Dispose() }
$magic = [System.Text.Encoding]::ASCII.GetString($header, 0, $read)
if ($magic -ne 'PGDMP') {
    if ($read -ge 2 -and $header[0] -eq 0x1F -and $header[1] -eq 0x8B) {
        Write-RestoreLog 'ERROR: this is a gzip file (deploy/backup/pg-backup.sh, Docker/VPS format). Restore it with deploy/backup/pg-restore.sh.' 'Red'
    }
    else {
        Write-RestoreLog 'ERROR: not a pg_dump custom-format archive (no PGDMP header). backup-raqmi.ps1 and the API only produce pg_dump -Fc files.' 'Red'
    }
    exit 1
}
if ($backupItem.Name -notmatch '^raqmi_.+_\d{8}_\d{6}\.dump$') {
    Write-RestoreLog "WARNING: '$($backupItem.Name)' does not follow raqmi_<db>_<yyyyMMdd_HHmmss>.dump; restoring it anyway." 'Yellow'
}

# Reading the whole table of contents proves the archive is a complete,
# readable pg_dump file - and gives the number of tables it carries data for.
$toc = & $pgRestore --list $resolvedBackup
Assert-LastExitCode -Step "pg_restore --list (archive unreadable or truncated): $resolvedBackup"
$expectedTables = @($toc | Where-Object { $_ -match '^\d+;\s+\d+\s+\d+\s+TABLE DATA\s' }).Count
$archiveInfo = @($toc | Where-Object { $_ -match '^;\s+(Archive created at|dbname:|Dumped from database version:)' })
if ($expectedTables -eq 0) {
    Write-RestoreLog 'ERROR: the archive contains no table data - not a Raqmi System database dump.' 'Red'
    exit 1
}

# --- 3. Admin connection ----------------------------------------------------

$adminPassword = $env:RAQMI_POSTGRES_ADMIN_PASSWORD
if ([string]::IsNullOrWhiteSpace($adminPassword)) {
    $adminSecure = Read-Host -AsSecureString "Password of the PostgreSQL admin user '$PgAdminUser'"
    $adminPassword = ConvertTo-PlainText -Secure $adminSecure
}
if ([string]::IsNullOrWhiteSpace($adminPassword)) {
    Write-RestoreLog 'ERROR: the PostgreSQL admin password cannot be empty.' 'Red'
    exit 1
}

$timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$scratchDb = '{0}_restore_{1}' -f $database, $timestamp
$previousDb = '{0}_before_restore_{1}' -f $database, $timestamp
if ($previousDb.Length -gt 63) {
    Write-RestoreLog "ERROR: database name '$database' is too long to derive the temporary names (63-character PostgreSQL limit)." 'Red'
    exit 1
}

# SQL always reaches psql through STDIN, never through -c: Windows PowerShell
# 5.1 does not escape double quotes embedded in native-command arguments, so
# an identifier such as public."__EFMigrationsHistory" would be mangled.
function Invoke-Psql {
    param(
        [Parameter(Mandatory = $true)][string]$Db,
        [Parameter(Mandatory = $true)][string]$Sql,
        [string]$User = $PgAdminUser
    )
    $result = $Sql | & $psql -X -q -tA -h $pgHost -p $pgPort -U $User -d $Db -v ON_ERROR_STOP=1
    Assert-LastExitCode -Step "psql ($User@$Db): $Sql"
    return ("$result").Trim()
}

# Ordinary tables outside the system schemas and not owned by an extension:
# exactly the set pg_dump writes a TABLE DATA entry for.
$countTablesSql = @"
SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind = 'r' AND n.nspname NOT IN ('pg_catalog', 'information_schema')
  AND n.nspname NOT LIKE 'pg\_%'
  AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e');
"@ -replace "`r?`n", ' '

$listSchemasSql = "SELECT string_agg(nspname, ',' ORDER BY nspname) FROM pg_namespace WHERE nspname NOT IN ('pg_catalog', 'information_schema', 'public') AND nspname NOT LIKE 'pg\_%';"

$env:PGPASSWORD = $adminPassword
$transcriptStarted = $false
$apiTaskDisabled = $false
$backupTaskDisabled = $false
$scratchCreated = $false
$swapped = $false
$exitCode = 1
$safetyDump = $null
$liveExists = $false

try {
    $logDir = Join-Path $InstallDir 'logs'
    New-Item -ItemType Directory -Force -Path $logDir | Out-Null
    try {
        Start-Transcript -Path (Join-Path $logDir ('restore_{0}.log' -f $timestamp)) | Out-Null
        $transcriptStarted = $true
    }
    catch {
        Write-RestoreLog ('WARNING: could not start the transcript: {0}' -f $_.Exception.Message) 'Yellow'
    }

    $null = Invoke-Psql -Db 'postgres' -Sql 'SELECT 1;'
    $liveExists = (Invoke-Psql -Db 'postgres' -Sql "SELECT count(*) FROM pg_database WHERE datname = '$database';") -eq '1'

    # --- 4. Confirmation ----------------------------------------------------

    Write-Host ''
    Write-Host '=================================================================' -ForegroundColor Yellow
    Write-Host ' Raqmi System - DATABASE RESTORE' -ForegroundColor Yellow
    Write-Host '================================================================='
    Write-Host " Backup file      : $resolvedBackup"
    Write-Host (' File size / date : {0:N0} bytes, {1:yyyy-MM-dd HH:mm:ss}' -f $backupItem.Length, $backupItem.LastWriteTime)
    foreach ($line in $archiveInfo) { Write-Host (' Archive          : ' + $line.TrimStart(';').Trim()) }
    Write-Host " Tables with data : $expectedTables"
    Write-Host " Target           : database '$database' on ${pgHost}:$pgPort"
    if ($liveExists) {
        Write-Host " Current database : will be dumped to pre-restore\ and kept as '$previousDb'"
    }
    else {
        Write-Host " Current database : '$database' does not exist - it will be created from the backup"
    }
    Write-Host " Grants           : $AppRoleSql"
    Write-Host ' The API is stopped during the restore; every user must log in again after.'
    Write-Host '================================================================='

    if (-not $Force) {
        $answer = Read-Host "Type the database name '$database' to confirm the restore"
        if ($answer -ne $database) {
            throw [System.OperationCanceledException]::new('Restore cancelled: confirmation did not match. Nothing was changed.')
        }
    }

    # --- 5. Stop the API and the backup task --------------------------------

    $apiTask = Get-ScheduledTask -TaskName $ApiTaskName -ErrorAction SilentlyContinue
    if ($null -ne $apiTask) {
        Write-RestoreLog "Stopping scheduled task '$ApiTaskName'..."
        Disable-ScheduledTask -TaskName $ApiTaskName | Out-Null
        $apiTaskDisabled = $true
        Stop-ScheduledTask -TaskName $ApiTaskName -ErrorAction SilentlyContinue
    }
    else {
        Write-RestoreLog "WARNING: scheduled task '$ApiTaskName' not found - make sure no API is connected." 'Yellow'
    }
    $backupTask = Get-ScheduledTask -TaskName $BackupTaskName -ErrorAction SilentlyContinue
    if ($null -ne $backupTask) {
        Disable-ScheduledTask -TaskName $BackupTaskName | Out-Null
        $backupTaskDisabled = $true
    }

    # Stopping the task ends start-api.ps1; the API it launched may survive it.
    $apiExe = Join-Path $InstallDir 'api\RaqmiSystem.Api.exe'
    $apiProcesses = @(Get-Process -Name 'RaqmiSystem.Api' -ErrorAction SilentlyContinue |
        Where-Object { [string]::IsNullOrEmpty($_.Path) -or $_.Path -ieq $apiExe })
    foreach ($process in $apiProcesses) {
        Write-RestoreLog ('Stopping RaqmiSystem.Api.exe (PID {0})...' -f $process.Id)
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
    for ($i = 0; $i -lt 30; $i++) {
        $left = @(Get-Process -Name 'RaqmiSystem.Api' -ErrorAction SilentlyContinue |
            Where-Object { [string]::IsNullOrEmpty($_.Path) -or $_.Path -ieq $apiExe })
        if ($left.Count -eq 0) { break }
        Start-Sleep -Seconds 1
    }

    # --- 6. Safety dump of the current database -----------------------------

    if ($liveExists) {
        $safetyDir = Join-Path $backupRoot 'pre-restore'
        New-Item -ItemType Directory -Force -Path $safetyDir | Out-Null
        $safetyDump = Join-Path $safetyDir ('raqmi_{0}_{1}.dump' -f $database, $timestamp)
        $safetyPart = $safetyDump + '.part'
        Write-RestoreLog "Safety dump of the current database to $safetyDump..."
        & $pgDump -h $pgHost -p $pgPort -U $PgAdminUser -d $database -Fc --no-owner --no-privileges -f $safetyPart
        if ($LASTEXITCODE -ne 0 -or -not (Test-Path $safetyPart) -or (Get-Item $safetyPart).Length -le 0) {
            Remove-Item $safetyPart -Force -ErrorAction SilentlyContinue
            throw 'Safety dump of the current database failed - restore aborted, nothing was changed.'
        }
        Move-Item -Path $safetyPart -Destination $safetyDump -Force
        Write-RestoreLog ('Safety dump written ({0:N0} bytes).' -f (Get-Item $safetyDump).Length)
    }

    # --- 7. Restore into a scratch database ----------------------------------
    # Plain CREATE DATABASE, exactly like install-server.ps1 creates the live
    # one (template1, server default encoding/locale, owner = admin).

    Write-RestoreLog "Creating scratch database '$scratchDb'..."
    $null = Invoke-Psql -Db 'postgres' -Sql "CREATE DATABASE $scratchDb;"
    $scratchCreated = $true

    Write-RestoreLog 'Restoring the backup into the scratch database (single transaction)...'
    & $pgRestore -h $pgHost -p $pgPort -U $PgAdminUser -d $scratchDb `
        --no-owner --no-privileges --exit-on-error --single-transaction $resolvedBackup
    Assert-LastExitCode -Step 'pg_restore into the scratch database (the live database was not touched)'

    # --- 8. Verify the scratch database --------------------------------------

    $restoredTables = [int](Invoke-Psql -Db $scratchDb -Sql $countTablesSql)
    if ($restoredTables -ne $expectedTables) {
        throw "Restored $restoredTables tables but the archive carries data for $expectedTables - restore aborted before the swap."
    }
    $hasHistory = Invoke-Psql -Db $scratchDb -Sql "SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = 'public' AND c.relname = '__EFMigrationsHistory';"
    if ($hasHistory -ne '1') {
        throw 'The restored data has no public."__EFMigrationsHistory" table - not a Raqmi System database. Restore aborted before the swap.'
    }
    $migrationCount = Invoke-Psql -Db $scratchDb -Sql 'SELECT count(*) FROM public."__EFMigrationsHistory";'
    $lastMigration = Invoke-Psql -Db $scratchDb -Sql 'SELECT max("MigrationId") FROM public."__EFMigrationsHistory";'
    $userCount = Invoke-Psql -Db $scratchDb -Sql "SELECT CASE WHEN to_regclass('security.users') IS NULL THEN -1 ELSE (SELECT count(*) FROM security.users) END;"
    Write-RestoreLog "Scratch database verified: $restoredTables tables, $migrationCount migrations (last: $lastMigration), security.users rows: $userCount."
    if ($userCount -eq '0' -or $userCount -eq '-1') {
        Write-RestoreLog 'WARNING: the backup has no user account - nobody will be able to log in until one is seeded.' 'Yellow'
    }

    # Schema set of the backup vs the schemas create-app-role.sql grants.
    $sqlText = Get-Content -Path $AppRoleSql -Raw
    $sqlNoComments = [regex]::Replace($sqlText, '(?m)--.*$', '')
    $grantedSchemas = @([regex]::Matches($sqlNoComments, '(?im)^\s*GRANT\s+USAGE\s+ON\s+SCHEMA\s+(\w+)\s+TO\s+raqmi_app') |
        ForEach-Object { $_.Groups[1].Value.ToLowerInvariant() } | Sort-Object -Unique)
    $restoredSchemas = @((Invoke-Psql -Db $scratchDb -Sql $listSchemasSql) -split ',' |
        Where-Object { $_ } | Sort-Object -Unique)
    $notGranted = @($restoredSchemas | Where-Object { $grantedSchemas -notcontains $_ })
    $absentFromBackup = @($grantedSchemas | Where-Object { $restoredSchemas -notcontains $_ })
    if ($notGranted.Count -gt 0) {
        throw ('The backup has schemas that {0} does not grant ({1}): it is newer than these scripts. Use the create-app-role.sql of that version (-AppRoleSql). Restore aborted before the swap.' -f $AppRoleSql, ($notGranted -join ', '))
    }
    $grantSql = $AppRoleSql
    $filteredSql = $null
    if ($absentFromBackup.Count -gt 0) {
        # Older backup (e.g. rollback of an update): drop the GRANT / ALTER
        # DEFAULT PRIVILEGES statements naming schemas it does not have, keep
        # every other statement of the install script unchanged.
        Write-RestoreLog ('WARNING: the backup predates schemas {0}: their grants are skipped. Reinstall the API version matching this backup (api.previous) or migrate forward with update-server.ps1.' -f ($absentFromBackup -join ', ')) 'Yellow'
        $pattern = '(?ims)^[ \t]*(?:GRANT|ALTER[ \t]+DEFAULT[ \t]+PRIVILEGES)\b[^;]*?\bSCHEMA[ \t]+(?:' + (($absentFromBackup | ForEach-Object { [regex]::Escape($_) }) -join '|') + ')\b[^;]*;'
        $filteredText = [regex]::Replace($sqlText, $pattern, '')
        $filteredSql = Join-Path $env:TEMP ('raqmi-role-filtered-{0}.sql' -f [guid]::NewGuid().ToString('N'))
        Set-Content -Path $filteredSql -Value $filteredText -Encoding ascii
        $grantSql = $filteredSql
    }

    # --- 9. Swap -------------------------------------------------------------

    if ($liveExists) {
        Write-RestoreLog "Swapping: '$database' -> '$previousDb', '$scratchDb' -> '$database'..."
        $null = Invoke-Psql -Db 'postgres' -Sql "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$database' AND pid <> pg_backend_pid();"
        $null = Invoke-Psql -Db 'postgres' -Sql "ALTER DATABASE $database RENAME TO $previousDb;"
        try {
            $null = Invoke-Psql -Db 'postgres' -Sql "ALTER DATABASE $scratchDb RENAME TO $database;"
        }
        catch {
            Write-RestoreLog 'Second rename failed - putting the original database back under its name.' 'Red'
            & $psql -h $pgHost -p $pgPort -U $PgAdminUser -d postgres -c "ALTER DATABASE $previousDb RENAME TO $database;" | Out-Null
            throw
        }
    }
    else {
        $null = Invoke-Psql -Db 'postgres' -Sql "ALTER DATABASE $scratchDb RENAME TO $database;"
    }
    $scratchCreated = $false
    $swapped = $true

    # --- 10. Re-apply the raqmi_app grants -----------------------------------
    # Same mechanism as install-server.ps1: the password goes through a short-
    # lived ACL-restricted psql wrapper, never on a command line.

    Write-RestoreLog "Re-applying the '$appUser' grants ($grantSql)..."
    $roleWrapper = Join-Path $env:TEMP ('raqmi-role-{0}.psql' -f [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType File -Path $roleWrapper -Force | Out-Null
        & icacls $roleWrapper /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' | Out-Null
        Assert-LastExitCode -Step 'icacls: restrict role wrapper file'
        Set-Content -Path $roleWrapper -Encoding ascii -Value @(
            ("\set app_password '{0}'" -f ($appPassword -replace "'", "''"))
            ("\i '{0}'" -f ($grantSql -replace '\\', '/'))
        )
        & $psql -h $pgHost -p $pgPort -U $PgAdminUser -d $database -v ON_ERROR_STOP=1 -q -f $roleWrapper | Out-Null
        Assert-LastExitCode -Step 'psql: create-app-role.sql on the restored database'
    }
    finally {
        Remove-Item $roleWrapper -Force -ErrorAction SilentlyContinue
        if ($null -ne $filteredSql) { Remove-Item $filteredSql -Force -ErrorAction SilentlyContinue }
    }

    $ungranted = Invoke-Psql -Db $database -Sql (($countTablesSql.TrimEnd().TrimEnd(';')) + " AND NOT has_table_privilege('$appUser', c.oid, 'SELECT');")
    if ($ungranted -ne '0') {
        throw "$ungranted restored tables are not readable by '$appUser' after create-app-role.sql."
    }

    # Real login as the application role, with the configured password: what
    # /health/database alone does not prove (it answered "healthy" while 25
    # tables were unreadable - see create-app-role.sql).
    $env:PGPASSWORD = $appPassword
    try {
        $appCheck = Invoke-Psql -Db $database -User $appUser -Sql 'SELECT count(*) FROM public."__EFMigrationsHistory";'
    }
    finally {
        $env:PGPASSWORD = $adminPassword
    }
    Write-RestoreLog ("'{0}' logs in and reads every table ({1} migrations visible)." -f $appUser, "$appCheck".Trim()) 'Green'

    $exitCode = 0
}
catch [System.OperationCanceledException] {
    Write-RestoreLog $_.Exception.Message
    $exitCode = 2
}
catch {
    Write-RestoreLog ('ERROR: {0}' -f $_.Exception.Message) 'Red'
    $exitCode = 1
}
finally {
    if ($scratchCreated) {
        Write-RestoreLog "Dropping scratch database '$scratchDb' (the live database was not modified)."
        & $psql -h $pgHost -p $pgPort -U $PgAdminUser -d postgres -q -c "DROP DATABASE IF EXISTS $scratchDb;" | Out-Null
    }

    # --- 11. Restart --------------------------------------------------------
    $healthy = $false
    if ($backupTaskDisabled) { Enable-ScheduledTask -TaskName $BackupTaskName | Out-Null }
    if ($apiTaskDisabled) {
        Enable-ScheduledTask -TaskName $ApiTaskName | Out-Null
        Write-RestoreLog "Starting scheduled task '$ApiTaskName'..."
        Start-ScheduledTask -TaskName $ApiTaskName
        for ($attempt = 1; $attempt -le 30; $attempt++) {
            Start-Sleep -Seconds 2
            try {
                $api = Invoke-WebRequest -UseBasicParsing -Uri "http://localhost:$apiPort/health" -TimeoutSec 5
                $db = Invoke-WebRequest -UseBasicParsing -Uri "http://localhost:$apiPort/health/database" -TimeoutSec 5
                if ($api.StatusCode -eq 200 -and $db.StatusCode -eq 200) { $healthy = $true; break }
            }
            catch {
                # Not up yet.
            }
        }
        if ($healthy) { Write-RestoreLog "API healthy: /health and /health/database answer 200 on port $apiPort." 'Green' }
        else {
            Write-RestoreLog "WARNING: the API did not answer /health and /health/database within 60 s. Check $InstallDir\logs\api_*.log." 'Yellow'
            if ($exitCode -eq 0) { $exitCode = 3 }
        }
    }

    if ($swapped -and $exitCode -eq 0 -and $DropPreviousDatabase -and $liveExists) {
        Write-RestoreLog "Dropping the previous database '$previousDb' (-DropPreviousDatabase)."
        & $psql -h $pgHost -p $pgPort -U $PgAdminUser -d postgres -q -c "DROP DATABASE IF EXISTS $previousDb;" | Out-Null
    }

    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    $adminPassword = $null

    # --- 12. Recap ------------------------------------------------------------
    Write-Host ''
    Write-Host '================================================================='
    if ($exitCode -eq 0) { Write-Host ' RESTORE COMPLETED' -ForegroundColor Green }
    elseif ($exitCode -eq 2) { Write-Host ' RESTORE CANCELLED - nothing changed' }
    elseif ($swapped) { Write-Host ' RESTORE APPLIED WITH ERRORS - read the messages above' -ForegroundColor Red }
    else { Write-Host ' RESTORE FAILED - the live database was NOT modified' -ForegroundColor Red }
    Write-Host '================================================================='
    if ($exitCode -ne 2) {
        Write-Host " Restored file     : $resolvedBackup"
        if ($null -ne $safetyDump) { Write-Host " Safety dump       : $safetyDump" }
        if ($swapped -and $liveExists -and -not ($DropPreviousDatabase -and $exitCode -eq 0)) {
            Write-Host " Previous database : $previousDb (kept; drop it once the restore is validated:"
            Write-Host "                     psql -U $PgAdminUser -d postgres -c `"DROP DATABASE $previousDb;`")"
        }
        if ($swapped) {
            Write-Host " Migration level   : $lastMigration ($migrationCount migrations)"
            Write-Host '                     If it is older than the installed API, reinstall the matching'
            Write-Host '                     binaries (api.previous) or migrate forward with update-server.ps1.'
            Write-Host ' Undo this restore : restore the safety dump with this same script:'
            if ($null -ne $safetyDump) { Write-Host "                     restore-raqmi.ps1 -BackupFile `"$safetyDump`"" }
        }
        if ($transcriptStarted) { Write-Host " Transcript        : $(Join-Path $InstallDir 'logs')\restore_$timestamp.log" }
    }
    if ($transcriptStarted) { Stop-Transcript | Out-Null }
}

exit $exitCode
