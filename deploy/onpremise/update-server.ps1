# deploy/onpremise/update-server.ps1
#
# Updates an on-premise pilot server installed by install-server.ps1 to the
# version of THIS repository clone (git pull / checkout of the release tag
# first). Same building blocks as the installation, in the order an update
# needs them, with a backup taken before anything is changed.
#
# =============================================================================
# PREREQUISITE: run MANUALLY, in an ELEVATED PowerShell console, from an
# up-to-date clone of the repository (same prerequisites as install-server.ps1:
# .NET SDK 10 on PATH, native PostgreSQL). It never asks for the raqmi_app
# password nor regenerates the JWT key: both are read from the existing
# protected config file, which is left untouched.
# =============================================================================
#
# What it does, in order:
#   1. Pre-checks with no side effect: elevation, existing installation
#      (<InstallDir>\config\raqmi.env.ps1, api\RaqmiSystem.Api.exe), tools,
#      admin connection. Shows the git commit being deployed.
#   2. Builds FIRST, while the old version keeps running: dotnet tool restore,
#      dotnet publish (self-contained win-x64, as install-server.ps1) into
#      <InstallDir>\api.new. A build failure changes nothing.
#   3. Confirmation (skipped with -Force).
#   4. Disables and stops the "Raqmi System API" task (kills a leftover
#      RaqmiSystem.Api.exe) and disables "Raqmi System Backup".
#   5. Pre-update backup, as admin, same format as every other backup
#      (pg_dump -Fc --no-owner --no-privileges, raqmi_<db>_<ts>.dump) into
#      RAQMI_BACKUP_DIR\pre-update\ - outside the 7/4/6 retention.
#   6. EF Core migrations as admin: first remap-decoupage-migrations.sql
#      (renames the September module migration IDs in the EF history, a no-op
#      on any other database), then dotnet-ef database update, connection
#      passed through RAQMI_CONNECTION_STRING - the variable the design-time
#      factory DesignTimeRaqmiDbContextFactory actually reads.
#   7. create-app-role.sql (grants for the schemas new migrations created).
#   8. Binary swap: api -> api.previous (the one before is deleted),
#      api.new -> api.
#   9. RaqmiSystem.Api.exe --seed-security (idempotent: adds the permissions
#      and roles the new version introduces, never touches custom roles).
#  10. Only with -AllowedHosts: replaces the RAQMI_ALLOWEDHOSTS line of
#      raqmi.env.ps1 (the only change this script ever makes to that file).
#      Refreshes the operational scripts in <InstallDir>\scripts (start-api,
#      backup-raqmi, check-health, restore-raqmi, create-app-role.sql).
#  11. Re-enables the tasks, starts the API, polls /health and
#      /health/database, appends a line to logs\update-history.log.
#  12. Prints the rollback procedure with the real paths of this update.
#
# On failure before step 6 nothing was changed: the previous version is
# restarted. On failure from step 6 on, the API task is left DISABLED on
# purpose (a reboot must not start a half-updated server) and the rollback
# procedure is printed.
#
# Rollback (also printed at the end with real paths):
#   1. Disable-ScheduledTask / Stop-ScheduledTask 'Raqmi System API'
#   2. Rename <InstallDir>\api -> api.failed, api.previous -> api
#   3. scripts\restore-raqmi.ps1 -BackupFile <the pre-update dump>
#      (restores the data AND the grants, re-enables and starts the API)
#
# The PostgreSQL ADMIN password is asked interactively (or read from the
# RAQMI_POSTGRES_ADMIN_PASSWORD environment variable) - never a parameter.

[CmdletBinding()]
param(
    [string]$InstallDir = 'C:\RaqmiSystem',
    [string]$PgAdminUser = 'postgres',
    # Host names the API answers to (P1-10, see allowed-hosts.ps1). Empty (the
    # default): RAQMI_ALLOWEDHOSTS is left as it is in raqmi.env.ps1 - a server
    # installed before P1-10 has none and keeps answering to any name. 'auto' =
    # this server's names and addresses; 'a;b' = auto PLUS these names; '*' =
    # no host filtering. Given, it replaces the line in raqmi.env.ps1.
    [string]$AllowedHosts = '',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$ApiTaskName = 'Raqmi System API'
$BackupTaskName = 'Raqmi System Backup'

function Write-UpdateLog {
    param([Parameter(Mandatory = $true)][string]$Message, [string]$Color = '')
    if ($Color) { Write-Host ('[update-server] ' + $Message) -ForegroundColor $Color }
    else { Write-Host ('[update-server] ' + $Message) }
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
    Write-UpdateLog 'ERROR: this script must run in an elevated PowerShell console (Run as Administrator).' 'Red'
    exit 1
}

# --- 1. Pre-checks ----------------------------------------------------------

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$apiProject = Join-Path $repoRoot 'src\RaqmiSystem.Api\RaqmiSystem.Api.csproj'
$infraProject = Join-Path $repoRoot 'src\RaqmiSystem.Infrastructure\RaqmiSystem.Infrastructure.csproj'
$createRoleSql = Join-Path $repoRoot 'deploy\postgres\create-app-role.sql'
$remapMigrationsSql = Join-Path $repoRoot 'deploy\postgres\remap-decoupage-migrations.sql'

$configFile = Join-Path $InstallDir 'config\raqmi.env.ps1'
$apiDir = Join-Path $InstallDir 'api'
$newApiDir = Join-Path $InstallDir 'api.new'
$previousApiDir = Join-Path $InstallDir 'api.previous'
$scriptsDir = Join-Path $InstallDir 'scripts'
$logsDir = Join-Path $InstallDir 'logs'
$apiExe = Join-Path $apiDir 'RaqmiSystem.Api.exe'

foreach ($required in @($configFile, $apiExe, $apiProject, $infraProject, $createRoleSql, $remapMigrationsSql)) {
    if (-not (Test-Path $required)) {
        Write-UpdateLog "ERROR: not found: $required (is the server installed with install-server.ps1, and is this a full clone?)" 'Red'
        exit 1
    }
}
if ($null -eq (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-UpdateLog 'ERROR: dotnet was not found on PATH. Install the .NET SDK 10 (needed to build and migrate).' 'Red'
    exit 1
}

. $configFile

# Host names (P1-10): resolved now, so a wrong value stops the update before
# anything is touched; written at step 10.
. (Join-Path $PSScriptRoot 'allowed-hosts.ps1')
$currentAllowedHosts = $env:RAQMI_ALLOWEDHOSTS
$allowedHostsValue = $null
if (-not [string]::IsNullOrWhiteSpace($AllowedHosts)) {
    $allowedHostsValue = Resolve-RaqmiAllowedHosts -Requested $AllowedHosts
    Write-UpdateLog "Host names the API will answer to: $allowedHostsValue"
}

$pgHost = $env:RAQMI_POSTGRES__HOST
if ([string]::IsNullOrWhiteSpace($pgHost)) { $pgHost = 'localhost' }
$pgPort = $env:RAQMI_POSTGRES__PORT
if ([string]::IsNullOrWhiteSpace($pgPort)) { $pgPort = '5432' }
$database = $env:RAQMI_POSTGRES__DATABASE
$appPassword = $env:RAQMI_POSTGRES__PASSWORD
$backupRoot = $env:RAQMI_BACKUP_DIR
$apiPort = $env:RAQMI_API_PORT
if ([string]::IsNullOrWhiteSpace($apiPort)) { $apiPort = '5180' }
$psql = Join-Path $env:RAQMI_PG_BIN 'psql.exe'
$pgDump = Join-Path $env:RAQMI_PG_BIN 'pg_dump.exe'
foreach ($tool in @($psql, $pgDump)) {
    if (-not (Test-Path $tool)) {
        Write-UpdateLog "ERROR: PostgreSQL tool not found: $tool (check RAQMI_PG_BIN in $configFile)." 'Red'
        exit 1
    }
}
if ([string]::IsNullOrWhiteSpace($database) -or [string]::IsNullOrWhiteSpace($appPassword) -or [string]::IsNullOrWhiteSpace($backupRoot)) {
    Write-UpdateLog "ERROR: RAQMI_POSTGRES__DATABASE, RAQMI_POSTGRES__PASSWORD and RAQMI_BACKUP_DIR must be set in $configFile." 'Red'
    exit 1
}

$commit = 'unknown (not a git clone)'
if ($null -ne (Get-Command git -ErrorAction SilentlyContinue)) {
    # PowerShell 5.1 turns a redirected native stderr line into a terminating
    # error under 'Stop': relax it for this informational call only.
    $ErrorActionPreference = 'Continue'
    try {
        $described = & git -C $repoRoot describe --tags --always --dirty 2>$null
        if ($LASTEXITCODE -eq 0 -and $described) { $commit = "$described".Trim() }
    }
    catch {
        # Version label stays 'unknown'.
    }
    finally {
        $ErrorActionPreference = 'Stop'
    }
}

$adminPassword = $env:RAQMI_POSTGRES_ADMIN_PASSWORD
if ([string]::IsNullOrWhiteSpace($adminPassword)) {
    $adminSecure = Read-Host -AsSecureString "Password of the PostgreSQL admin user '$PgAdminUser'"
    $adminPassword = ConvertTo-PlainText -Secure $adminSecure
}
if ([string]::IsNullOrWhiteSpace($adminPassword)) {
    Write-UpdateLog 'ERROR: the PostgreSQL admin password cannot be empty.' 'Red'
    exit 1
}

$timestamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$preUpdateDump = Join-Path (Join-Path $backupRoot 'pre-update') ('raqmi_{0}_{1}.dump' -f $database, $timestamp)

$env:PGPASSWORD = $adminPassword
$apiTaskDisabled = $false
$backupTaskDisabled = $false
$stopped = $false
$databaseTouched = $false
$swapped = $false
$succeeded = $false
$healthy = $false
$transcriptStarted = $false

try {
    New-Item -ItemType Directory -Force -Path $logsDir | Out-Null
    try {
        Start-Transcript -Path (Join-Path $logsDir ('update_{0}.log' -f $timestamp)) | Out-Null
        $transcriptStarted = $true
    }
    catch {
        Write-UpdateLog ('WARNING: could not start the transcript: {0}' -f $_.Exception.Message) 'Yellow'
    }

    # SQL through stdin, never -c (PowerShell 5.1 mangles embedded quotes).
    $null = 'SELECT 1;' | & $psql -X -q -tA -h $pgHost -p $pgPort -U $PgAdminUser -d $database -v ON_ERROR_STOP=1
    Assert-LastExitCode -Step "psql: connect to '$database' as '$PgAdminUser' (PostgreSQL running? admin password correct?)"
    $lastMigrationBefore = ('SELECT max("MigrationId") FROM public."__EFMigrationsHistory";' |
        & $psql -X -q -tA -h $pgHost -p $pgPort -U $PgAdminUser -d $database -v ON_ERROR_STOP=1)
    Assert-LastExitCode -Step 'psql: read the current migration level'
    $lastMigrationBefore = "$lastMigrationBefore".Trim()

    Write-Host ''
    Write-Host 'Raqmi System - on-premise UPDATE' -ForegroundColor Cyan
    Write-Host "  Version to deploy : $commit ($repoRoot)"
    Write-Host "  Install dir       : $InstallDir"
    Write-Host "  Database          : $database on ${pgHost}:$pgPort (current last migration: $lastMigrationBefore)"
    Write-Host "  Pre-update backup : $preUpdateDump"
    Write-Host ''

    # --- 2. Build first (old version still running) --------------------------

    Write-UpdateLog 'Building the new API (dotnet publish, self-contained win-x64)...' 'Cyan'
    if (Test-Path $newApiDir) { Remove-Item -Recurse -Force $newApiDir }
    Push-Location $repoRoot
    try {
        & dotnet tool restore
        Assert-LastExitCode -Step 'dotnet tool restore'
        & dotnet publish $apiProject -c Release -r win-x64 --self-contained true -o $newApiDir
        Assert-LastExitCode -Step 'dotnet publish RaqmiSystem.Api'
    }
    finally {
        Pop-Location
    }
    if (-not (Test-Path (Join-Path $newApiDir 'RaqmiSystem.Api.exe'))) {
        throw "Publish finished but '$newApiDir\RaqmiSystem.Api.exe' was not produced."
    }

    # --- 3. Confirmation -------------------------------------------------------

    if (-not $Force) {
        Write-Host ''
        Write-Host 'The API will be stopped for the duration of the update (users must log in again).' -ForegroundColor Yellow
        $answer = Read-Host "Type the database name '$database' to start the update"
        if ($answer -ne $database) {
            throw [System.OperationCanceledException]::new('Update cancelled: confirmation did not match. Nothing was changed (api.new left on disk).')
        }
    }

    # --- 4. Stop the API and the backup task -----------------------------------

    $stopped = $true
    if ($null -ne (Get-ScheduledTask -TaskName $ApiTaskName -ErrorAction SilentlyContinue)) {
        Write-UpdateLog "Stopping scheduled task '$ApiTaskName'..."
        Disable-ScheduledTask -TaskName $ApiTaskName | Out-Null
        $apiTaskDisabled = $true
        Stop-ScheduledTask -TaskName $ApiTaskName -ErrorAction SilentlyContinue
    }
    if ($null -ne (Get-ScheduledTask -TaskName $BackupTaskName -ErrorAction SilentlyContinue)) {
        Disable-ScheduledTask -TaskName $BackupTaskName | Out-Null
        $backupTaskDisabled = $true
    }
    # start-api.ps1 ends with the task; the API it launched may survive it, and
    # its files would stay locked for the binary swap.
    foreach ($process in @(Get-Process -Name 'RaqmiSystem.Api' -ErrorAction SilentlyContinue |
            Where-Object { [string]::IsNullOrEmpty($_.Path) -or $_.Path -ieq $apiExe })) {
        Write-UpdateLog ('Stopping RaqmiSystem.Api.exe (PID {0})...' -f $process.Id)
        Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
    }
    for ($i = 0; $i -lt 30; $i++) {
        $left = @(Get-Process -Name 'RaqmiSystem.Api' -ErrorAction SilentlyContinue |
            Where-Object { [string]::IsNullOrEmpty($_.Path) -or $_.Path -ieq $apiExe })
        if ($left.Count -eq 0) { break }
        Start-Sleep -Seconds 1
    }

    # --- 5. Pre-update backup ---------------------------------------------------

    Write-UpdateLog "Pre-update backup to $preUpdateDump..." 'Cyan'
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $preUpdateDump) | Out-Null
    $partPath = $preUpdateDump + '.part'
    & $pgDump -h $pgHost -p $pgPort -U $PgAdminUser -d $database -Fc --no-owner --no-privileges -f $partPath
    if ($LASTEXITCODE -ne 0 -or -not (Test-Path $partPath) -or (Get-Item $partPath).Length -le 0) {
        Remove-Item $partPath -Force -ErrorAction SilentlyContinue
        throw 'Pre-update backup failed - update aborted before any change to the database or the binaries.'
    }
    Move-Item -Path $partPath -Destination $preUpdateDump -Force
    Write-UpdateLog ('Pre-update backup written ({0:N0} bytes).' -f (Get-Item $preUpdateDump).Length)

    # --- 6. Migrations (admin) ---------------------------------------------------
    # DesignTimeRaqmiDbContextFactory reads RAQMI_CONNECTION_STRING (or the
    # single-underscore RAQMI_POSTGRES_* variables), NOT RAQMI_POSTGRES__*: the
    # connection string is built here, quoted by DbConnectionStringBuilder, and
    # only ever lives in this process's environment.

    Write-UpdateLog 'Applying EF Core migrations (admin account)...' 'Cyan'
    $builder = New-Object System.Data.Common.DbConnectionStringBuilder
    $builder['Host'] = $pgHost
    $builder['Port'] = $pgPort
    $builder['Database'] = $database
    $builder['Username'] = $PgAdminUser
    $builder['Password'] = $adminPassword
    $env:RAQMI_CONNECTION_STRING = $builder.ConnectionString
    $databaseTouched = $true

    # A database migrated by the September module branch knows its twelve
    # migrations under older IDs; without this rename, database update would
    # replay them and stop on the first existing table. No-op everywhere else.
    Write-UpdateLog 'Renaming the September module migration IDs, if any (remap-decoupage-migrations.sql)...' 'Cyan'
    & $psql -X -q -h $pgHost -p $pgPort -U $PgAdminUser -d $database -v ON_ERROR_STOP=1 -f $remapMigrationsSql
    Assert-LastExitCode -Step 'psql: remap-decoupage-migrations.sql'

    Push-Location $repoRoot
    try {
        & dotnet tool run dotnet-ef -- database update --project $infraProject --startup-project $apiProject
        Assert-LastExitCode -Step 'dotnet-ef database update'
    }
    finally {
        Pop-Location
        Remove-Item Env:RAQMI_CONNECTION_STRING -ErrorAction SilentlyContinue
        $builder = $null
    }

    # --- 7. Grants (create-app-role.sql) ----------------------------------------

    Write-UpdateLog "Refreshing the 'raqmi_app' grants (create-app-role.sql)..." 'Cyan'
    $roleWrapper = Join-Path $env:TEMP ('raqmi-role-{0}.psql' -f [guid]::NewGuid().ToString('N'))
    try {
        New-Item -ItemType File -Path $roleWrapper -Force | Out-Null
        & icacls $roleWrapper /inheritance:r /grant:r '*S-1-5-32-544:F' '*S-1-5-18:F' | Out-Null
        Assert-LastExitCode -Step 'icacls: restrict role wrapper file'
        Set-Content -Path $roleWrapper -Encoding ascii -Value @(
            ("\set app_password '{0}'" -f ($appPassword -replace "'", "''"))
            ("\i '{0}'" -f ($createRoleSql -replace '\\', '/'))
        )
        & $psql -X -q -h $pgHost -p $pgPort -U $PgAdminUser -d $database -v ON_ERROR_STOP=1 -f $roleWrapper | Out-Null
        Assert-LastExitCode -Step 'psql: create-app-role.sql'
    }
    finally {
        Remove-Item $roleWrapper -Force -ErrorAction SilentlyContinue
    }

    # --- 8. Binary swap -----------------------------------------------------------

    Write-UpdateLog 'Swapping binaries: api -> api.previous, api.new -> api...' 'Cyan'
    if (Test-Path $previousApiDir) { Remove-Item -Recurse -Force $previousApiDir }
    Move-Item -Path $apiDir -Destination $previousApiDir
    try {
        Move-Item -Path $newApiDir -Destination $apiDir
    }
    catch {
        Move-Item -Path $previousApiDir -Destination $apiDir
        throw
    }
    $swapped = $true

    # --- 9. Security catalog -------------------------------------------------------
    # Runs as raqmi_app with the variables of the config file (dot-sourced
    # above), exactly as install-server.ps1 does.

    Write-UpdateLog 'Seeding the security catalog (new permissions and roles)...' 'Cyan'
    Remove-Item Env:RAQMI_INITIAL_ADMIN_EMAIL -ErrorAction SilentlyContinue
    Remove-Item Env:RAQMI_INITIAL_ADMIN_PASSWORD -ErrorAction SilentlyContinue
    & $apiExe --seed-security
    Assert-LastExitCode -Step 'RaqmiSystem.Api.exe --seed-security'

    # --- 10. Host names, operational scripts ------------------------------------------
    # Set-Content rewrites the existing file in place: its ACL (Administrators
    # + SYSTEM) is kept.

    if ($null -ne $allowedHostsValue) {
        $configLines = @(Get-Content -Path $configFile |
            Where-Object { $_ -notmatch '^\s*\$env:RAQMI_ALLOWEDHOSTS\s*=' -and $_ -notmatch '^# Host names the API answers to' })
        $configLines += '# Host names the API answers to (P1-10), set by update-server.ps1 -AllowedHosts.'
        $configLines += ('$env:RAQMI_ALLOWEDHOSTS = ' + "'" + ($allowedHostsValue -replace "'", "''") + "'")
        Set-Content -Path $configFile -Value $configLines -Encoding utf8
        Write-UpdateLog "RAQMI_ALLOWEDHOSTS written to $configFile."
    }

    New-Item -ItemType Directory -Force -Path $scriptsDir | Out-Null
    foreach ($script in @('start-api.ps1', 'backup-raqmi.ps1', 'check-health.ps1', 'restore-raqmi.ps1')) {
        Copy-Item -Path (Join-Path $PSScriptRoot $script) -Destination $scriptsDir -Force
    }
    Copy-Item -Path $createRoleSql -Destination $scriptsDir -Force

    $succeeded = $true
}
catch [System.OperationCanceledException] {
    Write-UpdateLog $_.Exception.Message
}
catch {
    Write-UpdateLog ('ERROR: {0}' -f $_.Exception.Message) 'Red'
}
finally {
    Remove-Item Env:PGPASSWORD -ErrorAction SilentlyContinue
    Remove-Item Env:RAQMI_CONNECTION_STRING -ErrorAction SilentlyContinue
    $adminPassword = $null

    if ($backupTaskDisabled) { Enable-ScheduledTask -TaskName $BackupTaskName | Out-Null }

    # --- 11. Restart and health -------------------------------------------------
    # Success: start the new version. Failure BEFORE the migrations (pre-update
    # backup failed): nothing was changed, start the previous version again.
    # Failure after: leave the API task disabled and print the rollback.
    $restartApi = $apiTaskDisabled -and ($succeeded -or -not $databaseTouched)
    if ($restartApi) {
        Enable-ScheduledTask -TaskName $ApiTaskName | Out-Null
        Write-UpdateLog "Starting scheduled task '$ApiTaskName'..."
        Start-ScheduledTask -TaskName $ApiTaskName
        for ($attempt = 1; $attempt -le 30; $attempt++) {
            Start-Sleep -Seconds 2
            try {
                $api = Invoke-WebRequest -UseBasicParsing -Uri "http://localhost:$apiPort/health" -TimeoutSec 5
                $db = Invoke-WebRequest -UseBasicParsing -Uri "http://localhost:$apiPort/health/database" -TimeoutSec 5
                if ($api.StatusCode -eq 200 -and $db.StatusCode -eq 200) {
                    $healthy = $true
                    # The version the API reports is the one compiled from Directory.Build.props
                    # (P1-11): record it next to the git label, it is what clients compare against.
                    try {
                        $reported = $api.Content | ConvertFrom-Json
                        if ($reported.version) { $commit = '{0} / API {1}' -f $commit, $reported.version }
                    }
                    catch {
                        # Informational only.
                    }
                    break
                }
            }
            catch {
                # Not up yet.
            }
        }
    }

    $result = 'FAILED'
    if ($succeeded -and $healthy) { $result = 'OK' }
    elseif ($succeeded) { $result = 'UNHEALTHY' }
    elseif (-not $stopped) { $result = 'NOT STARTED' }
    elseif (-not $databaseTouched) { $result = 'ABORTED' }
    try {
        Add-Content -Path (Join-Path $logsDir 'update-history.log') -Encoding utf8 -Value (
            '{0} | {1} | version {2} | migrations {3} | pre-update backup {4}' -f
            (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $result, $commit, $lastMigrationBefore, $preUpdateDump)
    }
    catch {
        Write-UpdateLog ('WARNING: could not write update-history.log: {0}' -f $_.Exception.Message) 'Yellow'
    }

    # --- 12. Recap and rollback -------------------------------------------------------
    Write-Host ''
    Write-Host '================================================================='
    switch ($result) {
        'OK' { Write-Host " UPDATE COMPLETED - API healthy on port $apiPort ($commit)" -ForegroundColor Green }
        'UNHEALTHY' { Write-Host " UPDATE APPLIED BUT THE API DID NOT ANSWER /health/database - check $logsDir\api_*.log" -ForegroundColor Yellow }
        'NOT STARTED' { Write-Host ' UPDATE NOT STARTED - the server was not modified' }
        'ABORTED' {
            Write-Host ' UPDATE ABORTED BEFORE ANY CHANGE - the previous version was restarted' -ForegroundColor Yellow
            if (-not $healthy) { Write-Host "  (it did not answer /health/database yet - check $logsDir\api_*.log)" -ForegroundColor Yellow }
        }
        default { Write-Host ' UPDATE FAILED - the API task is left DISABLED; follow the rollback below' -ForegroundColor Red }
    }
    Write-Host '================================================================='
    if ($stopped -and $result -ne 'ABORTED') {
        Write-Host ' Rollback (data + binaries), in an elevated console:'
        Write-Host "   1. Disable-ScheduledTask '$ApiTaskName'; Stop-ScheduledTask '$ApiTaskName'"
        if ($swapped) {
            Write-Host "   2. Rename-Item '$apiDir' 'api.failed'; Rename-Item '$previousApiDir' 'api'"
        }
        else {
            Write-Host "   2. (binaries were not swapped: '$apiDir' is still the previous version)"
        }
        if (Test-Path $preUpdateDump) {
            Write-Host "   3. powershell -NoProfile -ExecutionPolicy Bypass -File `"$(Join-Path $PSScriptRoot 'restore-raqmi.ps1')`" ``"
            Write-Host "        -InstallDir `"$InstallDir`" -BackupFile `"$preUpdateDump`""
            Write-Host '      (restores the data and the grants, re-enables and starts the API)'
        }
        else {
            Write-Host '   3. No pre-update backup was written: the database was not modified.'
            Write-Host "      Enable-ScheduledTask '$ApiTaskName'; Start-ScheduledTask '$ApiTaskName'"
        }
        Write-Host ' Keep the pre-update backup and api.previous until the new version is validated.'
    }
    if ($null -eq $allowedHostsValue -and [string]::IsNullOrWhiteSpace($currentAllowedHosts)) {
        Write-Host ' Host names: not restricted (installed before P1-10, AllowedHosts = *).' -ForegroundColor Yellow
        Write-Host '   To restrict them to this server''s names and addresses, run the update again with'
        Write-Host "   -AllowedHosts auto   (proposed: $(Resolve-RaqmiAllowedHosts -Requested 'auto'))"
        Write-Host '   or -AllowedHosts "auto;alias.hotel.local" if the workstations use a DNS alias.'
    }
    if ($transcriptStarted) {
        Write-Host " Transcript: $(Join-Path $logsDir ('update_{0}.log' -f $timestamp))"
        Stop-Transcript | Out-Null
    }
}

if ($succeeded -and $healthy) { exit 0 }
if ($succeeded) { exit 3 }
exit 1
