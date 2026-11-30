"""Outcome labels for signal calibration.

Label = 1 when the UNDERLYING reaches entry + target*ATR (calls; minus for puts) before entry - stop*ATR, within
`horizon` minutes after the decision. Entry is the decision bar's close. If one bar touches both levels the stop is
assumed first (conservative). If the horizon runs past the available bars the label is NaN and the row is excluded.
This is an index-move proxy, not option P&L; option outcomes come from the Phase 4 simulator.
"""
from __future__ import annotations

import numpy as np
import pandas as pd


def label_events(bars: pd.DataFrame, events: pd.DataFrame, horizon: int = 30, target_atr: float = 1.0, stop_atr: float = 1.0) -> pd.Series:
    """bars: 1m with start (UTC), high, low. events: decision_at (bar close, UTC), direction ('Call'/'Put'), entry, atr."""
    b = bars.copy()
    b["start"] = pd.to_datetime(b["start"], utc=True)
    b = b.sort_values("start").set_index("start")
    out = []
    for ev in events.itertuples(index=False):
        decision = pd.Timestamp(ev.decision_at).tz_convert("UTC")
        window = b.loc[decision: decision + pd.Timedelta(minutes=horizon) - pd.Timedelta(seconds=1)]
        if len(window) < horizon or not np.isfinite(ev.atr) or ev.atr <= 0:
            out.append(np.nan)
            continue
        sign = 1 if str(ev.direction).lower() == "call" else -1
        target = ev.entry + sign * target_atr * ev.atr
        stop = ev.entry - sign * stop_atr * ev.atr
        result = 0.0
        for row in window.itertuples():
            hit_stop = row.low <= stop if sign > 0 else row.high >= stop
            hit_target = row.high >= target if sign > 0 else row.low <= target
            if hit_stop:
                break  # includes the both-in-one-bar case: stop assumed first
            if hit_target:
                result = 1.0
                break
        out.append(result)
    return pd.Series(out, index=events.index, name="label")
