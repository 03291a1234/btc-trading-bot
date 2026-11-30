import json
import os

import numpy as np
import pandas as pd
import pytest

from spxquant.calibration import Split, apply_isotonic, fit_isotonic, fit_logistic, fit_model
from spxquant.labels import label_events

T0 = pd.Timestamp("2026-11-02T15:00:00Z")


def bars(path):
    t = pd.date_range(T0, periods=len(path), freq="1min")
    p = np.asarray(path, dtype=float)
    return pd.DataFrame({"start": t, "open": p, "high": p + 0.1, "low": p - 0.1, "close": p})


def ev(direction, entry=100.0, atr=1.0, at=T0):
    return pd.DataFrame({"decision_at": [at], "direction": [direction], "entry": [entry], "atr": [atr]})


def test_target_before_stop():
    path = [100, 100.5, 101.5, 99] + [100] * 30
    assert label_events(bars(path), ev("Call"), horizon=30).iloc[0] == 1
    assert label_events(bars(path), ev("Put"), horizon=30).iloc[0] == 0


def test_stop_first_and_both_in_one_bar_is_stop():
    path = [100, 98.8] + [102] * 30
    assert label_events(bars(path), ev("Call"), horizon=30).iloc[0] == 0
    b = bars([100] * 31)
    b.loc[1, ["high", "low"]] = [102, 98]  # touches both levels
    assert label_events(b, ev("Call"), horizon=30).iloc[0] == 0


def test_insufficient_horizon_is_nan_and_neither_hit_is_zero():
    assert np.isnan(label_events(bars([100] * 10), ev("Call"), horizon=30).iloc[0])
    assert label_events(bars([100] * 31), ev("Call"), horizon=30).iloc[0] == 0


def test_label_ignores_the_decision_bar_itself():
    # Decision at 15:01 (close of the 15:00 bar). The 15:00 bar's spike must not count.
    b = bars([100] * 40)
    b.loc[0, "high"] = 105
    assert label_events(b, ev("Call", at=T0 + pd.Timedelta(minutes=1)), horizon=30).iloc[0] == 0


def test_logistic_recovers_signal_and_isotonic_is_monotone():
    rng = np.random.default_rng(0)
    x = rng.normal(size=(4000, 1))
    y = (rng.random(4000) < 1 / (1 + np.exp(-(0.3 + 1.5 * x[:, 0])))).astype(float)
    coef, b0 = fit_logistic(x, y, l2=0.01)
    assert abs(coef[0] - 1.5) < 0.15 and abs(b0 - 0.3) < 0.15
    kx, ky = fit_isotonic(rng.random(500), (rng.random(500) < 0.5).astype(float))
    assert all(np.diff(kx) > 0) and all(np.diff(ky) >= 0)
    assert apply_isotonic(np.array([-1.0, 2.0]), kx, ky).tolist() == [ky[0], ky[-1]]


def test_fit_model_exports_csharp_schema_and_refuses_small_samples(tmp_path):
    rng = np.random.default_rng(1)
    dates = pd.date_range("2026-01-01", periods=400, freq="D").strftime("%Y-%m-%d")
    f = rng.normal(size=400)
    df = pd.DataFrame({"date": dates, "f": f, "label": (rng.random(400) < 1 / (1 + np.exp(-f))).astype(float)})
    m = fit_model(df, "OpeningRangeBreakout", ["f"], Split("2026-08-31", "2026-11-30"), {"horizonMinutes": 30, "targetAtr": 1.0, "stopAtr": 1.0}, "synthetic-test", "Synthetic")
    assert set(m) == {"schemaVersion", "strategy", "version", "label", "features", "means", "stds", "coefficients", "intercept", "isotonicX", "isotonicY", "training"}
    assert m["training"]["testCount"] > 0 and 0 <= m["training"]["testBrier"] <= 1
    assert m["training"]["trainTo"] < m["training"]["testFrom"]  # time-ordered, no overlap
    with pytest.raises(ValueError, match="too few samples"):
        fit_model(df.head(100), "OpeningRangeBreakout", ["f"], Split("2026-02-28", "2026-03-31"), {}, "x")
    # Keep the cross-language fixture current (read by the C# loader test).
    fixture = os.path.join(os.path.dirname(__file__), "..", "..", "tests", "fixtures", "models", "synthetic-orb.json")
    if os.environ.get("SPXQ_WRITE_FIXTURE"):
        with open(fixture, "w") as fh:
            json.dump(m, fh, indent=1)
