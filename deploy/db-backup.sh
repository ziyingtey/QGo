#!/bin/bash
# Daily SQL Server backup of the QMS database (install in /etc/cron.d/qgo-db-backup, see README).
# Writes a compressed .bak into BACKUP_DIR on the host and keeps the newest BACKUP_KEEP files.
# NOTE: this protects against `docker compose down -v` and bad migrations. It does NOT protect against losing
# the whole VM, so also copy BACKUP_DIR off the host (for example to Azure Blob storage).
cd "$(dirname "$0")" || exit 1

DEST="${BACKUP_DIR:-/var/backups/qgo}"
KEEP="${BACKUP_KEEP:-14}"
FILE="QMS_$(date -u +%Y%m%dT%H%M%SZ).bak"

mkdir -p "$DEST" || exit 1
echo "=== $(date -u +%FT%TZ) backup start ($FILE)"

# sqlcmd runs inside the db container; $MSSQL_SA_PASSWORD is already set there.
docker compose --env-file .env exec -T -e BAK="$FILE" db bash -c '
  mkdir -p /var/opt/mssql/backups &&
  /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -b \
    -Q "BACKUP DATABASE [QMS] TO DISK = N'\''/var/opt/mssql/backups/$BAK'\'' WITH COMPRESSION, INIT, CHECKSUM"
' || { echo "backup FAILED"; exit 1; }

docker compose --env-file .env cp "db:/var/opt/mssql/backups/$FILE" "$DEST/$FILE" || { echo "copy FAILED"; exit 1; }
docker compose --env-file .env exec -T -e BAK="$FILE" db bash -c 'rm -f "/var/opt/mssql/backups/$BAK"'

# Retention: keep the newest $KEEP backups.
ls -1t "$DEST"/QMS_*.bak 2>/dev/null | tail -n +"$((KEEP + 1))" | xargs -r rm -f

echo "=== $(date -u +%FT%TZ) backup end: $DEST/$FILE"
