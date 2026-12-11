#!/bin/bash
# Run after the API has created the schema (EnsureCreated). Applies schema.sql (IF NOT EXISTS guards), migrations and branch seed data to the QGo SQL Server container. Idempotent.
# Run on the server from deploy/:  sudo ./db/init-db.sh
set -uo pipefail
cd "$(dirname "$0")/.."
SQL() { docker compose --env-file .env exec -T db bash -c '/opt/mssql-tools18/bin/sqlcmd -C -I -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -b "$@"' _ "$@"; }
LOG=/var/log/qgo-db-init.log
run() { echo "== $1" | tee -a $LOG; if SQL -d QMS -i "$1" >>$LOG 2>&1; then echo "   ok"; else echo "   FAILED (see $LOG)"; FAILS="$FAILS $1"; fi; }
FAILS=""
SQL -Q "IF DB_ID('QMS') IS NULL CREATE DATABASE QMS" || exit 1
run /database/schema.sql
for m in 001_add_queue_timeline_and_movements 002_multi_service_redesign 003_ml_early_call_minutes \
         004_ml_training_v3_features 005_ml_training_v4_features 20260921_service_queues_tier_b \
         20261012_walk_in_device_id 20261026_branch_after_hours_drain 20261205_counter_defaults; do
  run /database/migrations/$m.sql
done
run /database/add-customer-expo-push-token.sql
# Branch seed data (staff seed with the public default password is intentionally NOT loaded; UAT accounts get fresh passwords)
for s in insert-branches-from-paste insert-service-types-all-branches insert-service-queues-all-branches \
         insert-counters-8-closed-per-branch insert-branch-operating-hours-all-branches; do
  run /database/$s.sql
done
# Default daily counter schedule (teller N -> counter N). Needs the UAT staff accounts, which server-setup.sh creates
# after this script on a brand-new server, so server-setup.sh runs this seed once more after the accounts exist.
# Idempotent: counters that already have a default (e.g. saved by a manager) are never overwritten.
run /database/seed-counter-defaults-all-branches.sql
SQL -d QMS -h -1 -W -Q "SET NOCOUNT ON; SELECT 'branches=' + CAST((SELECT COUNT(*) FROM BRANCHES) AS varchar) + ' services=' + CAST((SELECT COUNT(*) FROM SERVICES) AS varchar) + ' counters=' + CAST((SELECT COUNT(*) FROM COUNTERS) AS varchar)"
echo "FAILED:${FAILS:- none}"
