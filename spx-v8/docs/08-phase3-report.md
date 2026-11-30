# Phase 3 report: indicators and signal engine

Date: 2026-11-30. Instrument decision recorded: **SPXW debit verticals**, worst case ≤ $100 (see the migration plan, D-1).
Everything below was run in this session unless marked **not run**.

## Delivered

| Area | What |
|---|---|
| Indicators (`Domain/Indicators`) | EMA (SMA-seeded), Wilder RMA, RSI, true range, ATR, ADX / +DI / −DI, ROC, momentum acceleration, realized volatility, prior N-bar range, session-anchored average (VWAP or TWAP), slope, opening range. Null during warm-up, never back-filled. |
| Regime (5 m, confirmed) | `TrendUp` / `TrendDown` (EMA 9 > 21 > 50 or reverse, ADX ≥ 20, DI agreement), `Compression` (ADX < 20, ATR in bottom 20% of the last 20 bars), `Range`, `Transition`, `Unknown` (warm-up) |
| Strategies (1 m entry timing) | **A** trend pullback (CALL), **B** rally rejection (PUT), **C** session-average mean reversion, **D** opening-range breakout (15 m OR, before 11:30), **E** compression breakout, **F** momentum continuation. Each candidate carries human-readable rationale. |
| **G** no-trade layer | Vetoes everything on: market closed, unknown calendar, outside the entry window, insufficient history, a data gap in the last 15 minutes, stale bars (> 2 min), realized vol above 60%. Vetoed candidates are kept for research but are never actionable. |
| Score (0–100) | `ScoreModel`: logistic regression on standardized features, then isotonic calibration, fitted **offline on labeled outcomes**. Score = 100 × calibrated P(target before stop). Per-feature contributions explain each score. **Without a fitted model a strategy is UNCALIBRATED: no score, not eligible for paper trading.** |
| Research (Python) | `labels.py` (+k·ATR before −k·ATR within H minutes; stop assumed first when both happen in one bar; truncated horizons excluded), `calibration.py` (time-ordered train / calibration / test split, minimum sample sizes, test Brier score), `tools/fit_score_model.py` (API → label → fit → `config/models/*.json`) |
| Application / API | `SignalService` (live evaluation, each candidate audited once; walk-forward session history), `/signals/current`, `/signals/history`, `/signals/models`; model files validated at startup |
| Dashboard | Signals panel: regime, no-trade reasons, candidates with rationale and score status |

### Design decisions

- **One feature implementation.** Python gets features from the C# engine (`/signals/history`) rather than reimplementing them, so research and runtime can't drift (backlog P3-06 resolved this way).
- **Live and history use the same code and the same input window** (the last 1,200 confirmed 1 m bars). A test proves the history row for 10:00 equals what live evaluation saw at 10:00.
- **SPX has no volume**, so a true VWAP is impossible on the index (vendors report 0). Strategy C and the features use a session **TWAP**, and the docs, rationale and `AnchorKind` parameter all say so. A VWAP from a volume proxy (SPY/ES) would be a different instrument and is not added silently. Relative volume is unavailable for the same reason.
- **Parameters are untested starting hypotheses** (common-practice values), not optimized. Phase 8 freezes them per walk-forward fold.

## Validation results

| Check | Result |
|---|---|
| `dotnet test` with `SPXQ_TEST_PG` (TimescaleDB) | **190 passed, 0 failed, 0 skipped**: Domain 104, Application 13, Infrastructure 40, Api 33 |
| No-repaint property (P3-02) | Passed for 11 indicator series (25 random prefixes each) and for the full engine at 40 times, with the forming bar and future bars present |
| Mutation: engine uses unconfirmed bars | Suite **failed as expected**; restored |
| Mutation: an indicator peeks one bar ahead | Suite **failed as expected**; restored |
| Golden values | EMA, RSI extremes, ATR, ADX direction, ROC, zero realized vol on a constant-return path, TWAP reset, VWAP null without volume |
| Scenarios (synthetic) | ORB fires exactly once on the cross and not after 11:30; trend pullback; compression breakout; every no-trade gate |
| Python `pytest` | **19 passed** (labels, logistic recovery of known coefficients, isotonic monotonicity, export schema, small-sample refusal) |
| Cross-language contract | A model written by the Python code loads, validates and scores in C# (`tests/fixtures/models/synthetic-orb.json`, SYNTHETIC) |
| Web `npm test` / build | **4 passed** / passed |
| Strategy performance | **Not run, and not claimed.** No recorded data was available in this environment, so no labels, fits or win rates exist. |

## Known limitations

- **No fitted models**, so every strategy is UNCALIBRATED. Fitting needs your recorded sessions: roughly 300+ candidates per strategy across a time-ordered split (likely several months for the rarer strategies).
- Strategy rules are first hypotheses. Strategies B, C and F aren't covered by dedicated scenario tests (only by the no-repaint and engine-level tests); A, D and E are.
- Labels are an **index-move proxy**. Option and spread P&L (fills, spreads, fees) arrive with the Phase 4 backtester and the Phase 5 vertical selection.
- The engine needs about 320 minutes of history, so the first recorded day is mostly `InsufficientHistory`.
- `/signals/history` recomputes every minute of a session (~390 evaluations); fine for research, not meant for high-frequency polling.
