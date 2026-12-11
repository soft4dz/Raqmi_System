# On-premise pilot deployment (Windows server, no VPS)

This document covers the pilot deployment mode chosen for the first hotel
unit: a Windows PC installed on site acts as the server, running native
PostgreSQL and the API as a local process, with the WPF desktop clients
connecting over the local network. There is no VPS, no Docker and no reverse
proxy in this mode. The VPS/Docker path described in `docs/deployment.md`
remains the target for later generalization; nothing in this mode diverges
from it at the code level (see "Assumed limitations" below).

## Architecture

~~~text
+---------------------------------------------+
| Windows server PC (in the hotel unit)       |
|                                             |
|  PostgreSQL 18 (native Windows service)     |
|      ^ localhost:5432, role raqmi_app       |
|  RaqmiSystem.Api.exe (self-contained)       |
|      ^ scheduled task, SYSTEM, at boot      |
|      ^ listens on http://0.0.0.0:5180       |
|  Daily pg_dump backup (03:30, 7d/4w/6m)     |
+---------------------------------------------+
                 ^ LAN, HTTP :5180
                 | (firewall: Domain/Private profiles only)
    +------------+------------+------ ...
    |                         |
  Workstation 1             Workstation N
  RaqmiSystem.Desktop       RaqmiSystem.Desktop
  (installed via RaqmiSystem-Setup.exe)
~~~

Everything the runtime needs lives under one directory on the server
(default `C:\RaqmiSystem`):

| Path | Content |
|---|---|
| `C:\RaqmiSystem\api` | Self-contained published API (`RaqmiSystem.Api.exe`) |
| `C:\RaqmiSystem\api.previous` | The API binaries replaced by the last `update-server.ps1` run (binary rollback) |
| `C:\RaqmiSystem\config\raqmi.env.ps1` | Protected environment file (secrets) - ACL restricted to Administrators + SYSTEM |
| `C:\RaqmiSystem\scripts` | Copies of `start-api.ps1`, `backup-raqmi.ps1`, `check-health.ps1` used by the scheduled tasks, plus `restore-raqmi.ps1` and the `create-app-role.sql` it re-applies |
| `C:\RaqmiSystem\logs` | API console logs (JSON lines, 30-day rotation), `health-status.txt`, `restore_*.log` / `update_*.log` transcripts and `update-history.log` |
| `C:\RaqmiSystem\backups` | `daily\` / `weekly\` / `monthly\` pg_dump files (`-DataDir` at install time), plus `pre-update\` and `pre-restore\` safety dumps (never pruned) |

## Prerequisites (server PC)

* Windows 10/11 with Windows PowerShell 5.1 (built in).
* PostgreSQL installed natively (the scripts default to
  `C:\Program Files\PostgreSQL\18\bin`; pass `-PgBin` for another version),
  with its Windows service running and the password of the admin user
  (`postgres` by default) known.
* .NET SDK 10 - **for the installation only**. It runs the EF Core
  migrations and `dotnet publish`; the published API is self-contained and
  does not need any runtime installed afterwards.
* A clone of this repository (the installer resolves paths relative to
  itself).
* The server connected to the hotel LAN with a **static IP or a DHCP
  reservation** - the workstations are pointed at that address.
* The network connection classified as **Private** (or joined to a domain).
  The firewall rule created by the installer only allows the API port on the
  Domain/Private profiles; on a Public-profile network the clients will not
  reach the API, by design.

## Installation

Open PowerShell **as Administrator** in the repository root and run:

~~~powershell
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\onpremise\install-server.ps1
~~~

Optional parameters: `-ApiPort 5180`, `-DataDir C:\RaqmiSystem\backups`,
`-PgBin "C:\Program Files\PostgreSQL\18\bin"`, `-PgAdminUser postgres`,
`-InstallDir C:\RaqmiSystem`.

The script prompts interactively for the PostgreSQL admin password and for
the password to set on the `raqmi_app` role (leave the latter empty to
generate a random one). Passwords are never accepted as command-line
arguments - they would persist in the console history. It also offers to
create the initial administrator account (seeded with
`MustChangePassword = true`, so the temporary password entered there must be
changed at first login).

It then performs, in order (mirroring `docs/deployment.md`):

1. Creates the `raqmi_system` database if absent.
2. Applies the EF Core migrations as the admin user (`dotnet tool restore` +
   `dotnet-ef database update`) - migrations run **before**
   `create-app-role.sql`, whose `GRANT`s need the schemas to exist.
3. Runs `deploy/postgres/create-app-role.sql` to create the least-privilege
   `raqmi_app` role the API connects as. Re-running the installer never
   resets an existing `raqmi_app` password (the SQL script is idempotent by
   design).
4. Publishes the API self-contained (`dotnet publish -r win-x64
   --self-contained true`) to `C:\RaqmiSystem\api`.
5. Writes `C:\RaqmiSystem\config\raqmi.env.ps1` with
   `ASPNETCORE_ENVIRONMENT=Production`, `ASPNETCORE_URLS=http://0.0.0.0:<port>`,
   the `RAQMI_POSTGRES__*` variables (user `raqmi_app`) and the
   `RAQMI_JWT__*` variables including a freshly generated random 64-byte
   signing key (`JwtOptions.Validate()` refuses to start outside Development
   without a key of at least 32 bytes). The file's ACL is restricted to
   Administrators + SYSTEM via `icacls`. It also writes
   `RAQMI_ALLOWEDHOSTS`, the host names the API answers to (see
   "Host names" below).
6. Seeds the security catalog (`RaqmiSystem.Api.exe --seed-security`) and
   the optional initial administrator.
7. Registers the **"Raqmi System API"** scheduled task: SYSTEM account,
   at-boot trigger, restart on failure, running
   `scripts\start-api.ps1` (which dot-sources the protected config, rotates
   logs older than 30 days, and redirects the API's JSON console output to
   `logs\api_<timestamp>.log`). A scheduled task is used instead of a
   Windows service on purpose: the API is a plain console executable, not a
   service - making it one would require a wrapper (NSSM or similar) or code
   changes, while the Task Scheduler provides boot start, a SYSTEM identity
   and restart-on-failure with no extra dependency.
8. Opens Windows Firewall inbound TCP on the API port, rule
   **"Raqmi System API"**, profiles **Domain and Private only** - never
   Public.
9. Registers the **"Raqmi System Backup"** daily scheduled task at 03:30
   running `scripts\backup-raqmi.ps1`.
10. Starts the API task, polls `http://localhost:<port>/health`, and prints
    a recap with the URL to configure on the workstations.

### Host names (`AllowedHosts`, P1-10)

The API answers only to the host names listed in `RAQMI_ALLOWEDHOSTS`; a
request addressed to any other name (the `Host` header) is refused with
`400 Bad Request - Invalid Hostname`. This blocks DNS-rebinding and
Host-header tricks. The installer fills the list itself
(`deploy/onpremise/allowed-hosts.ps1`): `localhost`, `127.0.0.1`, `[::1]`,
the computer name, its full DNS name when the server is in a domain, and
every IPv4 address of the server. The value is printed at the start and in
the recap.

`-AllowedHosts` changes it:

~~~powershell
# Workstations use a DNS alias: keep the automatic list and add the alias
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\onpremise\install-server.ps1 -AllowedHosts "raqmi.hotel.local"
# No filtering at all (the behaviour before P1-10)
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\onpremise\install-server.ps1 -AllowedHosts "*"
~~~

To change it later, edit the `$env:RAQMI_ALLOWEDHOSTS` line of
`C:\RaqmiSystem\config\raqmi.env.ps1` (names separated by `;`, no port, no
`http://`) and restart the task `Raqmi System API`, or run
`update-server.ps1 -AllowedHosts ...`. **If the server's IP address changes**
(DHCP) and the workstations use the address, add the new one - better, give
the server a fixed address or a DNS name. `appsettings.Production.json`
keeps `"*"`: a server whose config file has no `RAQMI_ALLOWEDHOSTS` line
keeps answering to every name.

The API is reached directly here, without a proxy, so `X-Forwarded-For` is
ignored: the audit and the sign-in limit see the workstation's own address.
A proxy installed on the server itself (IIS, Caddy) is trusted
automatically through the loopback; one on another machine must be declared
(`RAQMI_SECURITY__FORWARDEDHEADERS__KNOWNPROXIES__0=<its address>`, see
`docs/security.md`).

### Verifying the server

~~~powershell
Invoke-WebRequest http://localhost:5180/health
Invoke-WebRequest http://localhost:5180/health/database
# or the packaged probe (exit code 0/1 + logs\health-status.txt):
powershell -NoProfile -ExecutionPolicy Bypass -File C:\RaqmiSystem\scripts\check-health.ps1
~~~

`check-health.ps1` writes its result to
`C:\RaqmiSystem\logs\health-status.txt` (a plain state file was chosen over
the Windows event log: no event-source registration needed, and whoever
investigates an incident opens that logs directory anyway). It can be
registered as a repeating scheduled task for a local alert signal - the
exact command is in the script's header comment.

## Backups

`C:\RaqmiSystem\scripts\backup-raqmi.ps1` is the Windows-native equivalent
of `deploy/backup/pg-backup.sh`: native `pg_dump.exe` in custom format
(`-Fc`, compressed by default - chosen over `Compress-Archive`/gzip pipes as
the most robust single-tool option on Windows), same retention (7 daily,
4 weekly kept on Sundays, 6 monthly kept on the 1st), and the same
guarantees: a failed dump exits non-zero and leaves no partial file (the
dump is written to a `.part` file renamed only after success).

The dump connects as `raqmi_app` with the password read from the protected
config file, passed via the `PGPASSWORD` environment variable only. If a
future migration adds a brand-new schema, extend and re-run
`create-app-role.sql` so `raqmi_app` (and therefore the backup) can read it.

### Restoring a backup (`restore-raqmi.ps1`)

`C:\RaqmiSystem\scripts\restore-raqmi.ps1` restores one backup file into the
live `raqmi_system` database. It accepts exactly the format every on-premise
backup is produced in - `pg_dump -Fc --no-owner --no-privileges`, file
`raqmi_<db>_<yyyyMMdd_HHmmss>.dump`, whether it comes from the daily task,
from the "Sauvegarder maintenant" button (`BackupService`), or from
`pre-update\` / `pre-restore\`. It refuses anything else (a gzip'ed `.sql.gz`
from the Docker path is pointed to `deploy/backup/pg-restore.sh`).

~~~powershell
# Elevated console. A bare file name is looked up in daily, weekly, monthly,
# pre-update and pre-restore under RAQMI_BACKUP_DIR.
powershell -NoProfile -ExecutionPolicy Bypass -File C:\RaqmiSystem\scripts\restore-raqmi.ps1 `
  -BackupFile raqmi_raqmi_system_20261207_033000.dump
~~~

It asks for the PostgreSQL admin password (never a parameter; the
`RAQMI_POSTGRES_ADMIN_PASSWORD` environment variable is honoured for
automation) and for the database name as confirmation (`-Force` skips the
latter). Then, in order:

1. **Checks without side effects**: file exists, is not empty nor a `.part`,
   starts with the `PGDMP` magic, and its whole table of contents reads
   (`pg_restore --list`), which also gives the number of tables it carries.
2. **Stops the API**: disables and stops the "Raqmi System API" task, kills a
   surviving `RaqmiSystem.Api.exe`, disables "Raqmi System Backup".
3. **Safety dump** of the current database into `backups\pre-restore\`.
4. **Restores into a scratch database** `raqmi_system_restore_<ts>` with
   `pg_restore --single-transaction --exit-on-error`. The live database is
   not touched: if anything fails up to here, it is dropped and the API is
   restarted on the untouched data.
5. **Verifies** the scratch database: as many tables as the archive carries,
   EF migrations history present, schemas compatible with
   `create-app-role.sql`.
6. **Swaps**: `raqmi_system` becomes `raqmi_system_before_restore_<ts>`
   (kept; `-DropPreviousDatabase` drops it on success), the scratch database
   becomes `raqmi_system`.
7. **Re-applies `create-app-role.sql`** - backups carry no GRANT
   (`--no-privileges`) - then checks that `raqmi_app` can `SELECT` every table
   and logs in with the configured password.
8. **Restarts** the API and waits for `/health` and `/health/database`.

Exit code 0 = restored and healthy, 1 = failed, 2 = cancelled, 3 = restored
but the API did not answer in 60 s. The transcript is kept in
`logs\restore_<ts>.log`. To undo a restore, run the script again on the
safety dump it printed.

Restoring a backup **older than the installed version** (rollback of an
update) works: the grants of schemas the backup does not have yet are
skipped with a warning, and the matching binaries must be put back (see
"Updating the server"). A backup **newer** than the scripts is refused
before the swap.

The restore drill to play on the pilot server - and to play again after
each update and at least once a quarter - is the checklist "Exercice de
restauration" in [`docs/modules/sauvegarde.md`](modules/sauvegarde.md). A
quick readability test into a throw-away database is still possible by
hand:

~~~powershell
$pg = 'C:\Program Files\PostgreSQL\18\bin'
& "$pg\psql.exe" -h localhost -U postgres -d postgres -c "CREATE DATABASE raqmi_restore_test;"
& "$pg\pg_restore.exe" -h localhost -U postgres -d raqmi_restore_test --no-owner "C:\RaqmiSystem\backups\daily\<file>.dump"
& "$pg\psql.exe" -h localhost -U postgres -d raqmi_restore_test -c "SELECT count(*) FROM security.users;"
& "$pg\psql.exe" -h localhost -U postgres -d postgres -c "DROP DATABASE raqmi_restore_test;"
~~~

## Updating the server (`update-server.ps1`)

Bring the repository clone on the server to the new version first (`git
pull`, or `git checkout <tag>`), then, in an elevated console from the
repository root:

~~~powershell
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\onpremise\update-server.ps1
~~~

Optional parameters: `-InstallDir C:\RaqmiSystem`, `-PgAdminUser postgres`,
`-Force` (no confirmation), `-AllowedHosts` (see below). It reuses the
existing protected config file untouched (same `raqmi_app` password, same
JWT key) and only asks for the PostgreSQL admin password.

**Servers installed before P1-10** have no `RAQMI_ALLOWEDHOSTS` line and keep
answering to every host name: the update does not change that on its own,
it prints the proposed list at the end. To restrict it, run the update with
`-AllowedHosts auto` (or `-AllowedHosts "auto;raqmi.hotel.local"` when the
workstations use a DNS alias) after checking, on one workstation, the URL it
uses (`RAQMI_DESKTOP_API_URL` or `ApiBaseUrl`): its host must be in the
list. `-AllowedHosts` is the only change the update ever makes to
`raqmi.env.ps1` (it replaces that one line, ACL kept).

In order:

1. Pre-checks (installation present, tools, admin connection) and display of
   the version being deployed (`git describe`) and the current migration
   level.
2. **Builds first**, while the old version keeps serving: `dotnet publish`
   into `api.new`. A build failure changes nothing.
3. Confirmation, then stops the API (task disabled + stopped) and disables
   the backup task.
4. **Pre-update backup** (`backups\pre-update\raqmi_<db>_<ts>.dump`, same
   format as every backup). If it fails, the update stops and the previous
   version is restarted - nothing was changed.
5. `remap-decoupage-migrations.sql` (renames, in the EF history, the IDs of
   the twelve September module migrations re-timestamped in December - a
   no-op on any other database; see
   `docs/reorganisation/13-decoupage-appels-offres.md`), EF Core migrations as
   admin, then `create-app-role.sql` (grants of the new schemas).
6. Binary swap: `api` -> `api.previous`, `api.new` -> `api`.
7. `RaqmiSystem.Api.exe --seed-security` (new permissions and roles;
   idempotent, custom roles untouched).
8. Refreshes `scripts\` (including `restore-raqmi.ps1` and
   `create-app-role.sql`), re-enables the tasks, starts the API, checks
   `/health` and `/health/database`, and appends a line to
   `logs\update-history.log`.

If anything fails from the migrations on, the API task is **left disabled**
(a reboot must not start a half-updated server) and the script prints the
rollback with the real paths:

~~~powershell
Disable-ScheduledTask 'Raqmi System API'; Stop-ScheduledTask 'Raqmi System API'
Rename-Item C:\RaqmiSystem\api api.failed
Rename-Item C:\RaqmiSystem\api.previous api
powershell -NoProfile -ExecutionPolicy Bypass -File deploy\onpremise\restore-raqmi.ps1 `
  -InstallDir C:\RaqmiSystem -BackupFile C:\RaqmiSystem\backups\pre-update\raqmi_raqmi_system_<ts>.dump
~~~

The restore re-enables and starts the API. Workstations keep the client
version they had unless the release notes say otherwise; when they must
change, keep the previous `RaqmiSystem-Setup.exe` until the new version is
validated.

## Client workstations

Each workstation gets the same installer package,
`deploy/installer/output/RaqmiSystem-Setup.exe` (built as described in
`docs/deployment.md`; the output directory is git-ignored, so build it once
and carry the .exe to the site). The installer does not ask for the API URL.

Pointing a workstation at the server is a separate per-machine step. The
client resolves its API base URL in this order
(`src/RaqmiSystem.Desktop/DesktopSettings.cs`):

1. The `RAQMI_DESKTOP_API_URL` environment variable, if set.
2. `%APPDATA%\RaqmiSystem\desktop-settings.json`, if present.
3. The hard-coded fallback `http://localhost:5180`.

Either mechanism works; pick one per site and stick to it:

~~~powershell
# Option A - per-user environment variable:
[Environment]::SetEnvironmentVariable('RAQMI_DESKTOP_API_URL', 'http://<server-ip>:5180', 'User')

# Option B - settings file:
New-Item -ItemType Directory -Force -Path "$env:APPDATA\RaqmiSystem" | Out-Null
Set-Content -Path "$env:APPDATA\RaqmiSystem\desktop-settings.json" `
  -Value '{ "ApiBaseUrl": "http://<server-ip>:5180" }' -Encoding utf8
~~~

`<server-ip>` is the address printed in the installer's recap. Quick test
from a workstation: open `http://<server-ip>:5180/health` in a browser - it
must return the JSON health payload.

## Assumed limitations of this mode

* **Single site, LAN only.** The API is reachable only from the hotel's
  local network. There is no remote/multi-site access; that is exactly the
  pilot's scope.
* **HTTP on the LAN, no TLS.** The VPS path terminates TLS in Caddy; here
  clients talk plain HTTP to the server. This is acceptable for the pilot
  because the traffic never leaves the site's private network, the firewall
  rule excludes the Public profile, and the API still enforces JWT
  authentication and per-permission authorization on every endpoint. It
  would *not* be acceptable over the internet - which is why the later VPS
  migration reintroduces Caddy/TLS.
* **The later VPS switch changes no code.** The API reads all its
  configuration from `RAQMI_*` environment variables in both modes, the
  schema is owned by the same EF Core migrations, and CI already publishes
  the container image to ghcr.io on version tags. Moving to the VPS means
  following `docs/deployment.md` with a restored backup - plus repointing
  each workstation's API URL (the one per-machine step above).
* **Server PC availability = system availability.** No failover; if the PC
  is off, the clients cannot work. Backups (and restore drills) are the
  mitigation for data loss, not for downtime.

## Go-live checklist (on-premise pilot)

Before opening the system to the unit's staff:

- [ ] **Migrations applied**: `dotnet tool run dotnet-ef -- database update ...`
      ran without error during install (re-running it reports "No migrations
      were applied" when up to date).
- [ ] **`raqmi_app` role active**: `psql -U postgres -d raqmi_system -c "\du raqmi_app"`
      shows the role, and the API's `/health/database` returns 200 (the API
      connects as `raqmi_app`).
- [ ] **Unique JWT key generated**: `raqmi.env.ps1` contains the freshly
      generated `RAQMI_JWT__SIGNINGKEY` (never a value copied from another
      environment or from Git), and the file's ACL is restricted
      (`icacls C:\RaqmiSystem\config\raqmi.env.ps1` lists only
      Administrators and SYSTEM).
- [ ] **Backup task active and restore actually played**: task "Raqmi
      System Backup" exists (`Get-ScheduledTask 'Raqmi System Backup'`), a
      manual run produced a file under `backups\daily\`, and that file was
      restored with `restore-raqmi.ps1` following the "Exercice de
      restauration" checklist of `docs/modules/sauvegarde.md`, with its
      record filled in.
- [ ] **Firewall limited to the LAN**: rule "Raqmi System API" exists on
      Domain/Private profiles only, and the server's network connection is
      not classified Public.
- [ ] **Administrator created and password changed at first login**: the
      initial admin logs in from a workstation and replaces the temporary
      password (the account is seeded with `MustChangePassword = true`).
- [ ] **Client installed on every workstation**: `RaqmiSystem-Setup.exe`
      run, API URL configured, `/health` reachable from each machine, and a
      real login performed.
- [ ] **Host names restricted**: `raqmi.env.ps1` has a `RAQMI_ALLOWEDHOSTS`
      line other than `*`, and the host of every workstation's API URL is in
      it (a wrong one answers `400 Invalid Hostname`).
- [ ] **Rollback procedure understood**: updates go through
      `update-server.ps1`, which takes the pre-update backup and keeps
      `api.previous`; rolling back is the three steps printed at its end
      (see "Updating the server") - put `api.previous` back, then
      `restore-raqmi.ps1` on the pre-update dump - plus the previous client
      `RaqmiSystem-Setup.exe` on the workstations if the client changed.
      Keep the previous installer .exe, the pre-update backup and
      `api.previous` until the new version is validated.
