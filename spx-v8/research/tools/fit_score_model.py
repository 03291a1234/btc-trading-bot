"""Build a labeled dataset from the v8 API and fit a calibrated score model for one strategy.

    export SPXQ_API_KEY=...   # API running in RecordedReplay or TradierReadOnly mode with recorded bars
    python3 research/tools/fit_score_model.py --strategy OpeningRangeBreakout \
        --from 2026-11-02 --to 2027-03-31 --train-to 2027-01-31 --calib-to 2027-02-28 \
        --out config/models/opening-range-breakout.json

Uses ONLY recorded Observed bars. The report states sample counts and the out-of-sample Brier score; a model is not
evidence of profitability, and Phase 8 walk-forward validation decides whether a strategy is enabled.
"""
from __future__ import annotations

import argparse
import os
import sys

import pandas as pd

sys.path.insert(0, os.path.join(os.path.dirname(__file__), ".."))
from spxquant.api_client import ApiClient, signal_history  # noqa: E402
from spxquant.calibration import Split, fit_model, save  # noqa: E402
from spxquant.labels import label_events  # noqa: E402

FEATURES = ["direction", "anchor_dev_atr_dir", "dist_ema21_atr_dir", "roc5_1m_dir", "accel_1m_dir", "rsi14_1m",
            "adx14_5m", "atr_pct_5m", "rv30_1m", "minutes_since_open"]


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--strategy", required=True)
    ap.add_argument("--from", dest="start", required=True)
    ap.add_argument("--to", dest="end", required=True)
    ap.add_argument("--train-to", required=True)
    ap.add_argument("--calib-to", required=True)
    ap.add_argument("--horizon", type=int, default=30)
    ap.add_argument("--target-atr", type=float, default=1.0)
    ap.add_argument("--stop-atr", type=float, default=1.0)
    ap.add_argument("--out", required=True)
    ap.add_argument("--api", default="http://127.0.0.1:5080")
    a = ap.parse_args()
    api = ApiClient(a.api, os.environ["SPXQ_API_KEY"])

    rows = []
    for day in pd.bdate_range(a.start, a.end).strftime("%Y-%m-%d"):
        hist = signal_history(api, day)
        day_rows = []
        for r in hist["rows"]:
            for c in r["candidates"]:  # vetoed candidates are excluded: the no-trade layer would never act on them
                if c["strategy"] != a.strategy:
                    continue
                f = dict(r["features"])
                sign = 1 if c["direction"] == "Call" else -1
                f["direction"] = sign
                for k in ["anchor_dev_atr", "dist_ema21_atr", "roc5_1m", "accel_1m"]:
                    f[k + "_dir"] = None if f.get(k) is None else f[k] * sign
                day_rows.append({"date": day, "decision_at": c["decisionAt"], "direction": c["direction"], "entry": f["close"],
                                 "atr": f.get("atr14_1m") or float("nan"), **{k: f.get(k) for k in FEATURES}})
        if not day_rows:
            continue
        bars = api.bars("SPX", "1m", f"{day}T13:00:00Z", f"{day}T22:00:00Z")
        labels = label_events(bars, pd.DataFrame(day_rows), a.horizon, a.target_atr, a.stop_atr)
        for r, y in zip(day_rows, labels):
            r["label"] = y
        rows.extend(day_rows)
    df = pd.DataFrame(rows)
    print(f"{len(df)} candidates for {a.strategy}; labeled {df['label'].notna().sum() if len(df) else 0}")
    model = fit_model(df, a.strategy, FEATURES, Split(a.train_to, a.calib_to),
                      {"horizonMinutes": a.horizon, "targetAtr": a.target_atr, "stopAtr": a.stop_atr},
                      version=f"{a.strategy}-{a.start}-{a.end}")
    save(model, a.out)
    t = model["training"]
    print(f"wrote {a.out}: train {t['trainCount']} ({t['trainFrom']}..{t['trainTo']}), test {t['testCount']} "
          f"({t['testFrom']}..{t['testTo']}), test Brier {t['testBrier']:.4f}, test base rate {t['testBaseRate']:.3f}")
    print("A Brier score at or above base_rate*(1-base_rate) means the model adds nothing over the base rate.")


if __name__ == "__main__":
    main()
