"""Weekly QGo wait-model retraining from the live DB (thin wrapper around train_wait_model.py).

1. Counts ML_TRAINING_DATA rows with FeatureSchemaVersion='v4' (same query the trainer uses).
   Fewer than RETRAIN_MIN_ROWS -> keep the current model.
2. Runs train_wait_model.py --connection-string ... unchanged, in a scratch directory.
3. Scores the current and the candidate model on the SAME held-out set: the latest 20% of live rows
   by SnapshotAt (= the trainer's own temporal test split for the SQL source, so no leakage).
4. Swaps the candidate in only if its MAE is lower; the old model is kept in /models/backups.
Exit code: 0 = kept current, 10 = new model installed (caller restarts the sidecar), 1 = error.
Every run appends one JSON line to /models/logs/retrain.jsonl.
"""
import datetime as dt
import json
import os
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

import joblib
import numpy as np

sys.path.insert(0, "/app")
import train_wait_model as T  # noqa: E402

MODELS = Path("/models")
CURRENT = MODELS / "wait_model.joblib"
LOG = MODELS / "logs" / "retrain.jsonl"
MIN_ROWS = int(os.environ.get("RETRAIN_MIN_ROWS", "300"))
TEST_RATIO = 0.2


def log(entry: dict) -> None:
    entry["at_utc"] = dt.datetime.utcnow().strftime("%Y-%m-%dT%H:%M:%SZ")
    LOG.parent.mkdir(parents=True, exist_ok=True)
    with LOG.open("a") as f:
        f.write(json.dumps(entry) + "\n")
    print(json.dumps(entry), flush=True)


def predict(bundle, X):
    cols = list(bundle.get("feature_numeric") or []) + list(bundle.get("feature_categorical") or [])
    return bundle["pipeline"].predict(X[cols] if cols else X)


def main() -> int:
    conn = os.environ.get("QMS_SQL_CONNECTION", "")
    if not conn:
        log({"result": "error", "reason": "QMS_SQL_CONNECTION not set"})
        return 1

    raw = T.load_from_sql(conn)
    n = len(raw)
    if n < MIN_ROWS:
        log({"result": "kept_current", "reason": f"only {n} v4 rows (< {MIN_ROWS})", "v4_rows": n})
        return 0

    # Held-out set exactly as the trainer builds it for the SQL source.
    df = raw.copy()
    df["DataSource"] = "sql"
    df = T.ensure_features(T.clean_data(df))
    _, test = T.temporal_split(df, test_ratio=TEST_RATIO)
    y = test[T.TARGET].astype(float).values

    with tempfile.TemporaryDirectory() as tmp:
        tmp = Path(tmp)
        shutil.copy("/app/train_wait_model.py", tmp / "train_wait_model.py")
        if Path("/app/external_datasets").exists():
            shutil.copytree("/app/external_datasets", tmp / "external_datasets")
        proc = subprocess.run(
            [sys.executable, str(tmp / "train_wait_model.py"), "--connection-string", conn],
            cwd=tmp, capture_output=True, text=True,
        )
        (MODELS / "logs" / "last_train_stdout.txt").write_text(proc.stdout[-20000:] + "\n" + proc.stderr[-5000:])
        cand_path = tmp / "wait_model.joblib"
        if proc.returncode != 0 or not cand_path.exists():
            log({"result": "error", "reason": f"trainer exit {proc.returncode}", "v4_rows": n})
            return 1

        cand = joblib.load(cand_path)
        cur = joblib.load(CURRENT)
        mae_new = float(np.mean(np.abs(predict(cand, test) - y)))
        try:
            mae_cur = float(np.mean(np.abs(predict(cur, test) - y)))
        except Exception as e:  # incompatible old model -> any working model is better
            mae_cur = float("inf")
            print(f"current model could not score test set: {e}")

        entry = {"v4_rows": n, "test_rows": int(len(test)),
                 "mae_current": round(mae_cur, 3), "mae_candidate": round(mae_new, 3)}
        if mae_new < mae_cur:
            stamp = dt.datetime.utcnow().strftime("%Y%m%dT%H%M%SZ")
            (MODELS / "backups").mkdir(exist_ok=True)
            shutil.copy2(CURRENT, MODELS / "backups" / f"wait_model.{stamp}.joblib")
            if (MODELS / "model_metrics.json").exists():
                shutil.copy2(MODELS / "model_metrics.json", MODELS / "backups" / f"model_metrics.{stamp}.json")
            shutil.copy2(cand_path, MODELS / "wait_model.joblib.new")
            os.replace(MODELS / "wait_model.joblib.new", CURRENT)
            shutil.copy2(tmp / "model_metrics.json", MODELS / "model_metrics.json")
            log({**entry, "result": "swapped", "backup": f"backups/wait_model.{stamp}.joblib"})
            return 10
        log({**entry, "result": "kept_current", "reason": "candidate MAE not better"})
        return 0


if __name__ == "__main__":
    try:
        sys.exit(main())
    except Exception as e:
        log({"result": "error", "reason": repr(e)[:500]})
        sys.exit(1)
