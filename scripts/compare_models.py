"""Compare wait-time models on the SAME data, features and splits as ml/train_wait_model.py.

Models: formula baseline, Ridge, Random Forest, XGBoost (MSE and p75), HistGradientBoosting (MSE and p75).
Two test splits:
  A) production split   : temporal_split() from train_wait_model.py (latest 20% by EnqueueSequence)
  B) unseen branch-days : 20% of BranchCode groups held out entirely (BranchCode = one simulated branch-day)

Run (needs xgboost):  python scripts/compare_models.py
Output: scripts/model_comparison.json and a printed table.
"""
from __future__ import annotations

import json
import sys
import time
from pathlib import Path

import numpy as np
import pandas as pd
from sklearn.compose import ColumnTransformer
from sklearn.ensemble import HistGradientBoostingRegressor, RandomForestRegressor
from sklearn.impute import SimpleImputer
from sklearn.linear_model import Ridge
from sklearn.metrics import mean_absolute_error, mean_squared_error, r2_score
from sklearn.pipeline import Pipeline
from sklearn.preprocessing import OneHotEncoder, OrdinalEncoder, StandardScaler
from xgboost import XGBRegressor

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "ml"))
import train_wait_model as T  # noqa: E402

MONO = [T.MONOTONIC.get(f, 0) for f in T.FEATURE_NUMERIC] + [0] * len(T.FEATURE_CATEGORICAL)


def tree_pre() -> ColumnTransformer:
    return ColumnTransformer([
        ("num", "passthrough", T.FEATURE_NUMERIC),
        ("cat", OrdinalEncoder(handle_unknown="use_encoded_value", unknown_value=-1), T.FEATURE_CATEGORICAL),
    ])


def linear_pre() -> ColumnTransformer:
    return ColumnTransformer([
        ("num", Pipeline([("imp", SimpleImputer(strategy="median", add_indicator=True)),
                          ("sc", StandardScaler())]), T.FEATURE_NUMERIC),
        ("cat", OneHotEncoder(handle_unknown="ignore"), T.FEATURE_CATEGORICAL),
    ])


def models() -> dict:
    hgb_common = dict(max_depth=6, learning_rate=0.05, max_iter=600, min_samples_leaf=8,
                      categorical_features="from_dtype", monotonic_cst=MONO, random_state=42)
    xgb_common = dict(max_depth=6, learning_rate=0.05, n_estimators=600, min_child_weight=8,
                      tree_method="hist", monotone_constraints="(" + ",".join(map(str, MONO)) + ")",
                      random_state=42, n_jobs=-1)
    return {
        "Ridge (linear)": (Pipeline([("p", linear_pre()), ("m", Ridge(alpha=1.0))]), None),
        "Random Forest (MSE)": (Pipeline([("p", tree_pre()), ("m", RandomForestRegressor(
            n_estimators=300, min_samples_leaf=8, n_jobs=-1, random_state=42))]), None),
        "XGBoost (MSE)": (Pipeline([("p", tree_pre()), ("m", XGBRegressor(**xgb_common))]), None),
        "XGBoost (p75)": (Pipeline([("p", tree_pre()), ("m", XGBRegressor(
            objective="reg:quantileerror", quantile_alpha=0.75, **xgb_common))]), 0.75),
        "HistGB (MSE)": (Pipeline([("p", tree_pre()), ("m", HistGradientBoostingRegressor(**hgb_common))]), None),
        "HistGB (p75) = production": (Pipeline([("p", tree_pre()), ("m", HistGradientBoostingRegressor(
            loss="quantile", quantile=0.75, **hgb_common))]), 0.75),
    }


def pinball(y, p, q=0.75) -> float:
    d = y - p
    return float(np.mean(np.maximum(q * d, (q - 1) * d)))


def score(y, p) -> dict:
    p = np.maximum(0, p)
    return {"MAE": round(float(mean_absolute_error(y, p)), 2),
            "RMSE": round(float(np.sqrt(mean_squared_error(y, p))), 2),
            "R2": round(float(r2_score(y, p)), 3),
            "pinball75": round(pinball(y, p), 2),
            "coverage": round(float(np.mean(y <= p)), 3)}


def run_split(name: str, train: pd.DataFrame, test: pd.DataFrame) -> dict:
    Xtr, ytr = train[T.ALL_FEATURES], train[T.TARGET].astype(float).values
    Xte, yte = test[T.ALL_FEATURES], test[T.TARGET].astype(float).values
    out = {"Formula baseline": {**score(yte, T.formula_baseline(test).values), "train_s": 0.0}}
    for label, (pipe, _) in models().items():
        t0 = time.time()
        pipe.fit(Xtr, ytr)
        secs = time.time() - t0
        out[label] = {**score(yte, pipe.predict(Xte)), "train_s": round(secs, 1)}
    print(f"\n=== {name}  (train={len(train)}, test={len(test)}) ===")
    print(f"{'Model':28s} {'MAE':>7s} {'RMSE':>7s} {'R2':>7s} {'pinball':>8s} {'cover':>7s} {'sec':>6s}")
    for k, v in out.items():
        print(f"{k:28s} {v['MAE']:7.2f} {v['RMSE']:7.2f} {v['R2']:7.3f} {v['pinball75']:8.2f} "
              f"{v['coverage']:7.3f} {v['train_s']:6.1f}")
    return out


def main() -> None:
    df = T.load_from_csv(T.DEFAULT_CSV)
    df["DataSource"] = "primary"
    df = T.ensure_features(T.clean_data(df))

    train_a, test_a = T.temporal_split(df.copy(), 0.2)
    res = {"A_production_split": run_split("A) production split (latest 20% by EnqueueSequence)", train_a, test_a)}

    rng = np.random.RandomState(42)
    groups = df["BranchCode"].unique()
    held = set(rng.choice(groups, size=int(len(groups) * 0.2), replace=False))
    mask = df["BranchCode"].isin(held)
    res["B_unseen_branch_days"] = run_split("B) 20% of branch-days held out entirely", df[~mask], df[mask])

    (ROOT / "scripts" / "model_comparison.json").write_text(json.dumps(res, indent=2))
    print("\nSaved scripts/model_comparison.json")


if __name__ == "__main__":
    main()
