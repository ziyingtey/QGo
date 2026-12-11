#!/bin/bash
# Weekly ML retrain (installed in /etc/cron.d/qgo-ml-retrain). Restarts the sidecar only when a new model was installed.
cd "$(dirname "$0")"
echo "=== $(date -u +%FT%TZ) retrain start"
docker compose --env-file .env --profile jobs run --rm -T ml-retrain
rc=$?
if [ $rc -eq 10 ]; then docker compose --env-file .env restart ml && echo "new model installed; ml sidecar restarted"; fi
echo "=== $(date -u +%FT%TZ) retrain end (rc=$rc)"
