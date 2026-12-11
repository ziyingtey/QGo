#!/bin/bash
# One-time / re-runnable bootstrap on the Ubuntu VM (run as root from /opt/qgo/deploy).
# Usage: sudo QGO_HOST=<fqdn> UAT_BRANCH='<branch name>' ./server-setup.sh
set -euo pipefail
cd "$(dirname "$0")"
: "${QGO_HOST:?QGO_HOST required}"

# Docker
if ! command -v docker >/dev/null; then curl -fsSL https://get.docker.com | sh; fi
# 4 GB swap so SQL Server + image builds fit on a 4 GB VM
if ! swapon --show | grep -q /swapfile; then
  fallocate -l 4G /swapfile && chmod 600 /swapfile && mkswap /swapfile && swapon /swapfile
  grep -q /swapfile /etc/fstab || echo '/swapfile none swap sw 0 0' >> /etc/fstab
fi

# Secrets: generated here, root-only, never printed
umask 077
if [ ! -f .env ]; then
  rnd() { openssl rand -base64 64 | tr -dc 'A-Za-z0-9' | head -c "$1"; }
  {
    echo "QGO_HOST=$QGO_HOST"
    echo "SA_PASSWORD=$(rnd 28)Aa1"
    echo "JWT_KEY=$(rnd 64)"
    echo "WALKIN_SECRET=$(rnd 40)"
    echo "SMTP_DRYRUN=true"
    echo "RETRAIN_MIN_ROWS=300"
  } > .env
fi
# Optional SMTP values handed over in .smtp (never echoed); enables real email
if [ -f .smtp ]; then
  sed -i '/^SMTP_/d' .env && cat .smtp >> .env && rm -f .smtp
fi
chmod 600 .env; chown root:root .env

docker compose --env-file .env build
docker compose --env-file .env up -d db
for i in $(seq 1 60); do
  [ "$(docker inspect -f '{{.State.Health.Status}}' qgo-db-1 2>/dev/null)" = healthy ] && break; sleep 5
done
waithealthy() { for i in $(seq 1 60); do [ "$(docker inspect -f '{{.State.Health.Status}}' "$1" 2>/dev/null)" = healthy ] && return 0; sleep 5; done; echo "$1 not healthy"; return 1; }
# The API's EnsureCreated builds the full schema from the EF model on an empty DB
# (database/schema.sql lags the model, e.g. QUEUE_TICKETS.ServiceDay), then the SQL scripts add data on top.
docker compose --env-file .env up -d
waithealthy qgo-api-1
./db/init-db.sh
docker compose --env-file .env restart api
waithealthy qgo-api-1

# UAT accounts (only once)
if [ -n "${UAT_BRANCH:-}" ] && [ ! -f /root/.qgo-uat-accounts-created ]; then
  python3 db/create_uat_accounts.py "$UAT_BRANCH" /root/qgo-uat-accounts.txt > /root/uat.sql
  docker compose --env-file .env exec -T db bash -c '/opt/mssql-tools18/bin/sqlcmd -C -I -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -d QMS -b' < /root/uat.sql
  rm -f /root/uat.sql; touch /root/.qgo-uat-accounts-created
fi

# Weekly retrain: Sunday 19:00 UTC = Monday 03:00 Malaysia time
chmod +x ml-retrain-cron.sh db/init-db.sh
echo "0 19 * * 0 root $(pwd)/ml-retrain-cron.sh >> /var/log/qgo-ml-retrain.log 2>&1" > /etc/cron.d/qgo-ml-retrain
chmod 644 /etc/cron.d/qgo-ml-retrain
docker compose --env-file .env ps
