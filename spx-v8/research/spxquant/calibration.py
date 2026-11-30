"""Fit a calibrated probability model per strategy and export it for the C# engine (config/models/*.json).

Time-ordered split only (no shuffling): train dates < calibration dates < test dates. Logistic regression (L2, Newton)
on standardized features, then isotonic regression (pool-adjacent-violators) fitted on the calibration slice. The test
slice is used once, for the reported Brier score. Refuses to export when samples are too few.
"""
from __future__ import annotations

import json
from dataclasses import dataclass

import numpy as np
import pandas as pd

MIN_TRAIN, MIN_CALIB, MIN_TEST = 200, 50, 50


def fit_logistic(X: np.ndarray, y: np.ndarray, l2: float = 1.0, iters: int = 50) -> tuple[np.ndarray, float]:
    n, k = X.shape
    Xb = np.hstack([np.ones((n, 1)), X])
    w = np.zeros(k + 1)
    reg = np.eye(k + 1) * l2
    reg[0, 0] = 0  # no penalty on the intercept
    for _ in range(iters):
        p = 1 / (1 + np.exp(-Xb @ w))
        grad = Xb.T @ (p - y) + reg @ w
        hess = Xb.T @ (Xb * (p * (1 - p))[:, None]) + reg
        step = np.linalg.solve(hess, grad)
        w -= step
        if np.max(np.abs(step)) < 1e-9:
            break
    return w[1:], float(w[0])


def fit_isotonic(raw: np.ndarray, y: np.ndarray) -> tuple[list[float], list[float]]:
    """Pool-adjacent-violators; returns strictly increasing x knots with non-decreasing y in [0,1]."""
    order = np.argsort(raw, kind="mergesort")
    xs, ys = raw[order], y[order].astype(float)
    blocks = [[ys[i], 1.0, xs[i], xs[i]] for i in range(len(xs))]  # mean, weight, xmin, xmax
    merged: list[list[float]] = []
    for blk in blocks:
        merged.append(blk)
        while len(merged) > 1 and merged[-2][0] > merged[-1][0]:
            m2, w2, lo2, _ = merged[-2]
            m1, w1, _, hi1 = merged.pop()
            merged[-1] = [(m2 * w2 + m1 * w1) / (w2 + w1), w2 + w1, lo2, hi1]
    kx, ky = [], []
    for mean, _, lo, hi in merged:
        for x in ((lo + hi) / 2,):
            if not kx or x > kx[-1]:
                kx.append(float(x)); ky.append(float(min(max(mean, 0), 1)))
            else:
                ky[-1] = max(ky[-1], float(mean))
    if len(kx) == 1:
        kx = [kx[0] - 1e-6, kx[0] + 1e-6]; ky = [ky[0], ky[0]]
    return kx, ky


def apply_isotonic(raw: np.ndarray, kx: list[float], ky: list[float]) -> np.ndarray:
    return np.interp(raw, kx, ky)


@dataclass
class Split:
    train_to: str
    calib_to: str


def fit_model(df: pd.DataFrame, strategy: str, features: list[str], split: Split, label: dict, version: str,
              provenance: str = "Observed") -> dict:
    """df columns: date (YYYY-MM-DD), label (0/1), and the feature columns. Returns the C#-compatible model dict."""
    df = df.dropna(subset=features + ["label"]).sort_values("date")
    train = df[df["date"] <= split.train_to]
    calib = df[(df["date"] > split.train_to) & (df["date"] <= split.calib_to)]
    test = df[df["date"] > split.calib_to]
    if len(train) < MIN_TRAIN or len(calib) < MIN_CALIB or len(test) < MIN_TEST:
        raise ValueError(f"too few samples for {strategy}: train {len(train)}/{MIN_TRAIN}, calib {len(calib)}/{MIN_CALIB}, test {len(test)}/{MIN_TEST}")
    mu = train[features].mean().to_numpy()
    sd = train[features].std(ddof=0).replace(0, 1.0).to_numpy()
    z = lambda d: (d[features].to_numpy() - mu) / sd
    coef, intercept = fit_logistic(z(train), train["label"].to_numpy())
    raw = lambda d: 1 / (1 + np.exp(-(intercept + z(d) @ coef)))
    kx, ky = fit_isotonic(raw(calib), calib["label"].to_numpy())
    p_test = apply_isotonic(raw(test), kx, ky)
    y_test = test["label"].to_numpy()
    return {
        "schemaVersion": 1, "strategy": strategy, "version": version, "label": label,
        "features": features, "means": mu.tolist(), "stds": sd.tolist(), "coefficients": coef.tolist(), "intercept": intercept,
        "isotonicX": kx, "isotonicY": ky,
        "training": {
            "trainFrom": str(train["date"].iloc[0]), "trainTo": str(train["date"].iloc[-1]),
            "testFrom": str(test["date"].iloc[0]), "testTo": str(test["date"].iloc[-1]),
            "trainCount": int(len(train)), "testCount": int(len(test)),
            "testBrier": float(np.mean((p_test - y_test) ** 2)), "testBaseRate": float(y_test.mean()),
            "dataProvenance": provenance,
        },
    }


def save(model: dict, path: str) -> None:
    with open(path, "w") as fh:
        json.dump(model, fh, indent=1)
