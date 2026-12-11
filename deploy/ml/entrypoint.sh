#!/bin/sh
set -e
mkdir -p /models/backups /models/logs
# First boot: seed the persistent model volume with the model baked into the image.
if [ ! -f /models/wait_model.joblib ]; then
  cp /app/wait_model.joblib /models/wait_model.joblib
  [ -f /app/model_metrics.json ] && cp /app/model_metrics.json /models/model_metrics.json || true
  echo "Seeded /models with baked-in wait_model.joblib"
fi
case "$1" in
  serve)   exec python /app/serve_wait_model.py --model /models/wait_model.joblib --host 0.0.0.0 --port 5099 ;;
  retrain) shift; exec python /app/retrain.py "$@" ;;
  *)       exec "$@" ;;
esac
