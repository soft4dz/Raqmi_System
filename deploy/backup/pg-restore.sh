#!/usr/bin/env bash
#
# deploy/backup/pg-restore.sh
#
# Restores a backup into the PostgreSQL database of the docker compose stack
# (docker-compose.prod.yml). Counterpart of deploy/backup/pg-backup.sh; the
# Windows on-premise counterpart is deploy/onpremise/restore-raqmi.ps1.
#
# Usage:
#   deploy/backup/pg-restore.sh [--force] [--drop-previous] <backup-file>
#
#   --force          no confirmation prompt (scripts, CI drill)
#   --drop-previous  drop the replaced database once the restore succeeded
#                    (default: keep it as <db>_before_restore_<timestamp>)
#
# Accepted formats - exactly what the project produces, nothing else:
#   *.sql.gz  pg-backup.sh: plain SQL from `pg_dump --no-owner --no-privileges`
#             piped through gzip. Checked with `gzip -t` and its pg_dump header,
#             replayed with psql --single-transaction -v ON_ERROR_STOP=1.
#   *.dump    backup-raqmi.ps1 / the API's on-demand backup (on-premise):
#             `pg_dump -Fc --no-owner --no-privileges`, "PGDMP" magic. Copied
#             into the container (pg_restore needs a seekable file) and replayed
#             with pg_restore --single-transaction --exit-on-error. This is the
#             path for moving the on-premise pilot to the VPS.
# No other compression or encryption layer exists in either format.
#
# What it does (the live database is NOT touched before the swap, step 6):
#   1. Checks: file exists, non-empty, format (magic bytes + integrity), admin
#      connection, create-app-role.sql present when grants must be replayed.
#   2. Confirmation: type the database name (skipped with --force; refused
#      without a terminal).
#   3. Stops the API service (`docker compose stop api`) when the compose file
#      defines one; it is restarted on every exit path.
#   4. Safety dump of the CURRENT database, same pipeline as pg-backup.sh, into
#      $RAQMI_BACKUP_DIR/pre-restore/ (never pruned by the retention).
#   5. Restores into a NEW scratch database <db>_restore_<timestamp>, then
#      verifies it: tables restored == tables the dump carries data for, EF
#      migrations history present, schema set compatible with
#      create-app-role.sql.
#   6. Swap: <db> -> <db>_before_restore_<timestamp>, scratch -> <db>.
#   7. Re-applies deploy/postgres/create-app-role.sql when the API connects as
#      raqmi_app (the dump carries no GRANT: --no-privileges), then checks that
#      raqmi_app can SELECT every table.
#   8. Restarts the API and polls /health/database inside its container.
#
# Configuration: the same variables (and the same .env next to the compose
# file, parsed literally, never sourced) as pg-backup.sh:
#   RAQMI_COMPOSE_FILE, RAQMI_COMPOSE_SERVICE, RAQMI_BACKUP_DIR,
#   RAQMI_POSTGRES__DATABASE, RAQMI_POSTGRES_ADMIN_USER   (required)
#   RAQMI_POSTGRES__USER / RAQMI_POSTGRES__PASSWORD        (grants replay)
#   RAQMI_API_SERVICE    name of the API service (default: api)
# psql/pg_restore run INSIDE the postgres container over the local socket,
# like pg-backup.sh: no admin password is needed (see pg-backup.sh header).
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

FORCE=0
DROP_PREVIOUS=0
BACKUP_FILE=""
while [ $# -gt 0 ]; do
    case "$1" in
        --force) FORCE=1 ;;
        --drop-previous) DROP_PREVIOUS=1 ;;
        -h|--help) sed -n '2,52p' "${BASH_SOURCE[0]}"; exit 0 ;;
        -*) echo "[pg-restore] ERROR: unknown option '$1'." >&2; exit 1 ;;
        *)
            if [ -n "$BACKUP_FILE" ]; then
                echo "[pg-restore] ERROR: only one backup file can be restored at a time." >&2
                exit 1
            fi
            BACKUP_FILE="$1"
            ;;
    esac
    shift
done
if [ -z "$BACKUP_FILE" ]; then
    echo "Usage: $0 [--force] [--drop-previous] <backup-file>" >&2
    exit 1
fi

COMPOSE_FILE="${RAQMI_COMPOSE_FILE:-$REPO_ROOT/docker-compose.prod.yml}"
COMPOSE_SERVICE="${RAQMI_COMPOSE_SERVICE:-postgres}"
API_SERVICE="${RAQMI_API_SERVICE:-api}"
BACKUP_ROOT="${RAQMI_BACKUP_DIR:-/var/backups/raqmi}"
APP_ROLE_SQL="$REPO_ROOT/deploy/postgres/create-app-role.sql"

ENV_FILE="$REPO_ROOT/.env"
if [ -f "$ENV_FILE" ]; then
    # Same literal KEY=VALUE parsing as pg-backup.sh (never `source`).
    while IFS='=' read -r env_key env_value; do
        case "$env_key" in
            ''|'#'*) continue ;;
        esac
        [ -n "${!env_key:-}" ] && continue
        export "$env_key=$env_value"
    done < "$ENV_FILE"
fi

PG_DATABASE="${RAQMI_POSTGRES__DATABASE:?RAQMI_POSTGRES__DATABASE is not set (export it or define it in .env)}"
ADMIN_PG_USER="${RAQMI_POSTGRES_ADMIN_USER:?RAQMI_POSTGRES_ADMIN_USER is not set (export it or define it in .env)}"
APP_PG_USER="${RAQMI_POSTGRES__USER:-}"
APP_PG_PASSWORD="${RAQMI_POSTGRES__PASSWORD:-}"

log() { echo "[pg-restore] $*"; }
fail() { echo "[pg-restore] ERROR: $*" >&2; exit 1; }

# Database names are spliced into CREATE/ALTER/DROP DATABASE (no bind
# parameter there): plain lower-case identifiers only, never quoted.
[[ "$PG_DATABASE" =~ ^[a-z_][a-z0-9_]*$ ]] || fail "unexpected database name '$PG_DATABASE'."

compose() { docker compose -f "$COMPOSE_FILE" "$@"; }
# SQL goes through stdin; -X ignores any psqlrc, -tA prints bare values.
psql_admin() {
    local db="$1"
    compose exec -T "$COMPOSE_SERVICE" psql -X -q -tA -v ON_ERROR_STOP=1 -U "$ADMIN_PG_USER" -d "$db"
}

# --- 1. Checks ----------------------------------------------------------------

[ -f "$BACKUP_FILE" ] || fail "backup file not found: $BACKUP_FILE"
[ -s "$BACKUP_FILE" ] || fail "backup file is empty: $BACKUP_FILE"
case "$BACKUP_FILE" in
    *.part) fail "'$BACKUP_FILE' is a partial dump left by a failed backup, never a valid one." ;;
esac

MAGIC="$(head -c 5 "$BACKUP_FILE" | od -An -tx1 | tr -d ' \n')"
if [ "$MAGIC" = "5047444d50" ]; then           # "PGDMP"
    FORMAT=custom
elif [ "${MAGIC:0:4}" = "1f8b" ]; then          # gzip
    FORMAT=gzip
    gzip -t "$BACKUP_FILE" || fail "gzip integrity check failed: $BACKUP_FILE is truncated or corrupted."
    # `|| true`: head closing the pipe early makes gunzip exit on SIGPIPE,
    # which pipefail would otherwise report as a failure.
    DUMP_HEADER="$(gunzip -c "$BACKUP_FILE" 2> /dev/null | head -n 20 || true)"
    grep -q 'PostgreSQL database dump' <<< "$DUMP_HEADER" \
        || fail "$BACKUP_FILE is gzip but not a pg_dump plain SQL dump."
else
    fail "$BACKUP_FILE is neither a pg-backup.sh *.sql.gz nor a pg_dump -Fc *.dump archive."
fi
case "$(basename "$BACKUP_FILE")" in
    raqmi_*_[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]_[0-9][0-9][0-9][0-9][0-9][0-9].sql.gz|\
    raqmi_*_[0-9][0-9][0-9][0-9][0-9][0-9][0-9][0-9]_[0-9][0-9][0-9][0-9][0-9][0-9].dump) ;;
    *) log "WARNING: '$(basename "$BACKUP_FILE")' does not follow raqmi_<db>_<yyyyMMdd_HHmmss>.*; restoring it anyway." ;;
esac

TIMESTAMP="$(date +%Y%m%d_%H%M%S)"
SCRATCH_DB="${PG_DATABASE}_restore_${TIMESTAMP}"
PREVIOUS_DB="${PG_DATABASE}_before_restore_${TIMESTAMP}"
[ "${#PREVIOUS_DB}" -le 63 ] || fail "database name too long to derive the temporary names (63-character limit)."
CONTAINER_DUMP="/tmp/raqmi-restore-${TIMESTAMP}.dump"

echo "SELECT 1;" | psql_admin postgres > /dev/null \
    || fail "cannot connect as '$ADMIN_PG_USER' through the '$COMPOSE_SERVICE' service (is the stack up?)."
LIVE_EXISTS="$(echo "SELECT count(*) FROM pg_database WHERE datname = '$PG_DATABASE';" | psql_admin postgres)"

# Number of tables the dump carries data for: one COPY per table (plain), one
# TABLE DATA entry per table (custom) - empty tables included.
if [ "$FORMAT" = "gzip" ]; then
    EXPECTED_TABLES="$( (gunzip -c "$BACKUP_FILE" | grep -c '^COPY ') || true)"
else
    compose exec -T "$COMPOSE_SERVICE" sh -c "cat > '$CONTAINER_DUMP'" < "$BACKUP_FILE"
    EXPECTED_TABLES="$( (compose exec -T "$COMPOSE_SERVICE" pg_restore --list "$CONTAINER_DUMP" \
        | grep -cE '^[0-9]+; [0-9]+ [0-9]+ TABLE DATA ') || true)"
fi
[ "${EXPECTED_TABLES:-0}" -gt 0 ] || fail "the backup carries no table data - not a Raqmi System database dump."

GRANTS=0
if [ -n "$APP_PG_USER" ] && [ "$APP_PG_USER" != "$ADMIN_PG_USER" ]; then
    if [ "$APP_PG_USER" = "raqmi_app" ]; then
        [ -f "$APP_ROLE_SQL" ] || fail "create-app-role.sql not found at $APP_ROLE_SQL."
        [ -n "$APP_PG_PASSWORD" ] || fail "RAQMI_POSTGRES__PASSWORD is not set: create-app-role.sql needs it."
        GRANTS=1
    else
        log "WARNING: the API connects as '$APP_PG_USER' (not raqmi_app): create-app-role.sql is not replayed, grant that role yourself."
    fi
fi

HAS_API=0
COMPOSE_SERVICES="$(compose config --services)"
if grep -qx "$API_SERVICE" <<< "$COMPOSE_SERVICES"; then
    HAS_API=1
fi

# --- 2. Confirmation ------------------------------------------------------------

echo "================================================================="
echo " Raqmi System - DATABASE RESTORE (docker compose)"
echo "================================================================="
echo " Backup file      : $BACKUP_FILE ($FORMAT, $(du -h "$BACKUP_FILE" | cut -f1))"
echo " Tables with data : $EXPECTED_TABLES"
echo " Target           : database '$PG_DATABASE' in service '$COMPOSE_SERVICE' ($COMPOSE_FILE)"
if [ "$LIVE_EXISTS" = "1" ]; then
    echo " Current database : dumped to $BACKUP_ROOT/pre-restore/ and kept as '$PREVIOUS_DB'"
else
    echo " Current database : '$PG_DATABASE' does not exist - created from the backup"
fi
[ "$HAS_API" = "1" ] && echo " API service      : '$API_SERVICE' stopped during the restore, then restarted"
[ "$GRANTS" = "1" ] && echo " Grants           : $APP_ROLE_SQL"
echo "================================================================="

if [ "$FORCE" != "1" ]; then
    [ -t 0 ] || fail "no terminal to confirm on: re-run with --force."
    read -r -p "Type the database name '$PG_DATABASE' to confirm the restore: " ANSWER
    [ "$ANSWER" = "$PG_DATABASE" ] || { log "Restore cancelled: confirmation did not match. Nothing was changed."; exit 2; }
fi

# --- Cleanup on every exit path -----------------------------------------------

API_STOPPED=0
SCRATCH_CREATED=0
SWAPPED=0
SAFETY_DUMP=""
cleanup() {
    local status=$?
    set +e
    if [ "$SCRATCH_CREATED" = "1" ]; then
        log "Dropping scratch database '$SCRATCH_DB' (the live database was not modified)."
        echo "DROP DATABASE IF EXISTS $SCRATCH_DB;" | psql_admin postgres > /dev/null
    fi
    if [ "$FORMAT" = "custom" ]; then
        compose exec -T "$COMPOSE_SERVICE" rm -f "$CONTAINER_DUMP" > /dev/null 2>&1
    fi
    if [ "$API_STOPPED" = "1" ]; then
        log "Starting the '$API_SERVICE' service..."
        compose start "$API_SERVICE" > /dev/null
        local healthy=0
        for _ in $(seq 1 30); do
            sleep 2
            if compose exec -T "$API_SERVICE" curl -fsS http://localhost:8080/health/database > /dev/null 2>&1; then
                healthy=1
                break
            fi
        done
        if [ "$healthy" = "1" ]; then
            log "API healthy: /health/database answers 200."
        else
            log "WARNING: the API did not answer /health/database within 60 s (docker compose logs $API_SERVICE)."
            [ "$status" = "0" ] && status=3
        fi
    fi
    echo "================================================================="
    if [ "$status" = "0" ]; then echo " RESTORE COMPLETED"
    elif [ "$SWAPPED" = "1" ]; then echo " RESTORE APPLIED WITH ERRORS - read the messages above"
    else echo " RESTORE FAILED - the live database was NOT modified"
    fi
    echo "================================================================="
    echo " Restored file     : $BACKUP_FILE"
    [ -n "$SAFETY_DUMP" ] && echo " Safety dump       : $SAFETY_DUMP (undo: $0 $SAFETY_DUMP)"
    if [ "$SWAPPED" = "1" ] && [ "$LIVE_EXISTS" = "1" ] && ! { [ "$DROP_PREVIOUS" = "1" ] && [ "$status" = "0" ]; }; then
        echo " Previous database : $PREVIOUS_DB (kept; drop it once the restore is validated)"
    fi
    exit "$status"
}
trap cleanup EXIT

# --- 3. Stop the API ------------------------------------------------------------

if [ "$HAS_API" = "1" ]; then
    log "Stopping the '$API_SERVICE' service..."
    compose stop "$API_SERVICE" > /dev/null
    API_STOPPED=1
fi

# --- 4. Safety dump of the current database -------------------------------------

if [ "$LIVE_EXISTS" = "1" ]; then
    mkdir -p "$BACKUP_ROOT/pre-restore"
    SAFETY_PATH="$BACKUP_ROOT/pre-restore/raqmi_${PG_DATABASE}_${TIMESTAMP}.sql.gz"
    log "Safety dump of the current database to $SAFETY_PATH..."
    if ! compose exec -T "$COMPOSE_SERVICE" \
            pg_dump -U "$ADMIN_PG_USER" -d "$PG_DATABASE" --no-owner --no-privileges \
            | gzip > "$SAFETY_PATH.part" || [ ! -s "$SAFETY_PATH.part" ]; then
        rm -f "$SAFETY_PATH.part"
        fail "safety dump of the current database failed - restore aborted, nothing was changed."
    fi
    mv "$SAFETY_PATH.part" "$SAFETY_PATH"
    SAFETY_DUMP="$SAFETY_PATH"
fi

# --- 5. Restore into a scratch database, then verify it ---------------------------

log "Creating scratch database '$SCRATCH_DB'..."
echo "CREATE DATABASE $SCRATCH_DB;" | psql_admin postgres > /dev/null
SCRATCH_CREATED=1

log "Restoring the backup into the scratch database (single transaction)..."
if [ "$FORMAT" = "gzip" ]; then
    gunzip -c "$BACKUP_FILE" | compose exec -T "$COMPOSE_SERVICE" \
        psql -X -q -v ON_ERROR_STOP=1 --single-transaction -U "$ADMIN_PG_USER" -d "$SCRATCH_DB" > /dev/null \
        || fail "psql replay failed - the live database was not touched."
else
    compose exec -T "$COMPOSE_SERVICE" pg_restore -U "$ADMIN_PG_USER" -d "$SCRATCH_DB" \
        --no-owner --no-privileges --exit-on-error --single-transaction "$CONTAINER_DUMP" \
        || fail "pg_restore failed - the live database was not touched."
fi

# Ordinary tables outside the system schemas, not owned by an extension: the
# set pg_dump writes data for.
TABLES_SQL="SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
WHERE c.relkind = 'r' AND n.nspname NOT IN ('pg_catalog', 'information_schema') AND n.nspname NOT LIKE 'pg\_%'
  AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.classid = 'pg_class'::regclass AND d.objid = c.oid AND d.deptype = 'e')"

RESTORED_TABLES="$(echo "$TABLES_SQL;" | psql_admin "$SCRATCH_DB")"
[ "$RESTORED_TABLES" = "$EXPECTED_TABLES" ] \
    || fail "restored $RESTORED_TABLES tables but the backup carries data for $EXPECTED_TABLES - aborted before the swap."
HAS_HISTORY="$(echo "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename = '__EFMigrationsHistory';" | psql_admin "$SCRATCH_DB")"
[ "$HAS_HISTORY" = "1" ] || fail "no public.\"__EFMigrationsHistory\" table - not a Raqmi System database. Aborted before the swap."
MIGRATION_COUNT="$(echo 'SELECT count(*) FROM public."__EFMigrationsHistory";' | psql_admin "$SCRATCH_DB")"
LAST_MIGRATION="$(echo 'SELECT max("MigrationId") FROM public."__EFMigrationsHistory";' | psql_admin "$SCRATCH_DB")"
log "Scratch database verified: $RESTORED_TABLES tables, $MIGRATION_COUNT migrations (last: $LAST_MIGRATION)."

GRANT_SQL_TO_RUN="$APP_ROLE_SQL"
if [ "$GRANTS" = "1" ]; then
    GRANTED_SCHEMAS="$(sed 's/--.*$//' "$APP_ROLE_SQL" \
        | grep -oiE '^[[:space:]]*GRANT[[:space:]]+USAGE[[:space:]]+ON[[:space:]]+SCHEMA[[:space:]]+[a-z0-9_]+[[:space:]]+TO[[:space:]]+raqmi_app' \
        | awk '{print tolower($5)}' | sort -u || true)"
    [ -n "$GRANTED_SCHEMAS" ] || fail "no 'GRANT USAGE ON SCHEMA ... TO raqmi_app' found in $APP_ROLE_SQL."
    RESTORED_SCHEMAS="$(echo "SELECT nspname FROM pg_namespace WHERE nspname NOT IN ('pg_catalog', 'information_schema', 'public') AND nspname NOT LIKE 'pg\_%' ORDER BY 1;" \
        | psql_admin "$SCRATCH_DB" | sort -u)"
    NOT_GRANTED="$(comm -13 <(echo "$GRANTED_SCHEMAS") <(echo "$RESTORED_SCHEMAS") | tr '\n' ' ')"
    ABSENT="$(comm -23 <(echo "$GRANTED_SCHEMAS") <(echo "$RESTORED_SCHEMAS") | tr '\n' ' ')"
    [ -z "${NOT_GRANTED// /}" ] \
        || fail "the backup has schemas create-app-role.sql does not grant ($NOT_GRANTED): it is newer than this checkout. Aborted before the swap."
    if [ -n "${ABSENT// /}" ]; then
        # Older backup (rollback of an update): drop the GRANT / ALTER DEFAULT
        # PRIVILEGES statements naming schemas it does not have, keep the rest.
        log "WARNING: the backup predates schemas $ABSENT: their grants are skipped. Deploy the API version matching this backup, or migrate forward."
        GRANT_SQL_TO_RUN="$(mktemp)"
        awk -v absent=" $ABSENT " '
            BEGIN { skipping = 0 }
            {
                if (!skipping && match(toupper($0), /^[ \t]*(GRANT|ALTER[ \t]+DEFAULT[ \t]+PRIVILEGES)/)) {
                    line = $0; n = split(line, words, /[ \t;]+/)
                    for (i = 1; i < n; i++) {
                        if (toupper(words[i]) == "SCHEMA" && index(absent, " " tolower(words[i + 1]) " ") > 0) { skipping = 1 }
                    }
                }
                if (skipping) { if (index($0, ";") > 0) { skipping = 0 } ; next }
                print
            }' "$APP_ROLE_SQL" > "$GRANT_SQL_TO_RUN"
    fi
fi

# --- 6. Swap ----------------------------------------------------------------------

if [ "$LIVE_EXISTS" = "1" ]; then
    log "Swapping: '$PG_DATABASE' -> '$PREVIOUS_DB', '$SCRATCH_DB' -> '$PG_DATABASE'..."
    echo "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$PG_DATABASE' AND pid <> pg_backend_pid();" \
        | psql_admin postgres > /dev/null
    echo "ALTER DATABASE $PG_DATABASE RENAME TO $PREVIOUS_DB;" | psql_admin postgres > /dev/null
    if ! echo "ALTER DATABASE $SCRATCH_DB RENAME TO $PG_DATABASE;" | psql_admin postgres > /dev/null; then
        echo "ALTER DATABASE $PREVIOUS_DB RENAME TO $PG_DATABASE;" | psql_admin postgres > /dev/null
        fail "second rename failed - the original database was put back under its name."
    fi
else
    echo "ALTER DATABASE $SCRATCH_DB RENAME TO $PG_DATABASE;" | psql_admin postgres > /dev/null
fi
SCRATCH_CREATED=0
SWAPPED=1

# --- 7. Re-apply the raqmi_app grants -------------------------------------------------

if [ "$GRANTS" = "1" ]; then
    log "Re-applying the raqmi_app grants (create-app-role.sql)..."
    # The password travels on stdin (psql \set), never on a command line;
    # inside psql single quotes a quote is written twice.
    SQ="'"
    ESCAPED_APP_PASSWORD="${APP_PG_PASSWORD//$SQ/$SQ$SQ}"
    {
        printf '\\set app_password '"'"'%s'"'"'\n' "$ESCAPED_APP_PASSWORD"
        cat "$GRANT_SQL_TO_RUN"
    } | compose exec -T "$COMPOSE_SERVICE" psql -X -q -v ON_ERROR_STOP=1 -U "$ADMIN_PG_USER" -d "$PG_DATABASE" > /dev/null \
        || fail "create-app-role.sql failed on the restored database."
    [ "$GRANT_SQL_TO_RUN" != "$APP_ROLE_SQL" ] && rm -f "$GRANT_SQL_TO_RUN"

    UNGRANTED="$(echo "$TABLES_SQL AND NOT has_table_privilege('raqmi_app', c.oid, 'SELECT');" | psql_admin "$PG_DATABASE")"
    [ "$UNGRANTED" = "0" ] || fail "$UNGRANTED restored tables are not readable by raqmi_app after create-app-role.sql."
    log "raqmi_app can read every restored table."
fi

if [ "$DROP_PREVIOUS" = "1" ] && [ "$LIVE_EXISTS" = "1" ]; then
    log "Dropping the previous database '$PREVIOUS_DB' (--drop-previous)."
    echo "DROP DATABASE $PREVIOUS_DB;" | psql_admin postgres > /dev/null
fi

log "Restore done; restarting the API (if any) and checking its health..."
exit 0
