# Daily Options Dashboard — Prompt

Reusable prompt that produced `daily_option_dashboard.html`. Replace `[TODAY'S DATE]` before running.

```text
You are a senior hedge fund options trader and portfolio manager with 20+ years of experience. Today is [TODAY'S DATE]. Use real web search data for ALL prices, levels, catalysts, and analyst actions. Be specific with numbers. No vague statements. Output everything in TABULAR format with clear sentiment color-coding (🟢 bullish / 🟠 caution / 🔴 bearish).

==============================================================
SECTION 1 — MACRO PULSE
==============================================================
Pull and report in a table:
- ES / NQ / RTY futures (level + % change)
- VIX (level, % chg, and 5-day trend)
- DXY direction
- 10Y yield vs prior session
- WTI + Brent crude
- Gold + Bitcoin
- Key economic data today + this week
- Overnight macro / geopolitical news

End with 1-sentence market bias (RISK-ON / RISK-OFF / NEUTRAL).

==============================================================
SECTION 2 — UNIVERSE: MAG 7 + TOP 10 BULL + TOP 10 BEAR
==============================================================
Cover ALL of the following in tables:

A) MAG 7: NVDA, AAPL, MSFT, GOOGL, AMZN, META, TSLA
B) Watchlist add-ons: PLTR, AMD, AVGO, IONQ, OKLO
C) TOP 10 BULLISH stocks today: filter by avg volume >500K AND clear bullish catalyst (earnings beat, upgrade, breakout, sector rotation in)
D) TOP 10 BEARISH stocks today: filter by avg volume >500K AND clear bearish catalyst (downgrade, miss, breakdown, 52w-low)

For each ticker, complete this MAIN GRID:
| Ticker | Sentiment | Price | %Chg | Volume | Catalyst | Upgrade/Downgrade + PT | Support | Resistance | EM ±$ (1d) | IV % | Conviction (★) |

==============================================================
SECTION 3 — EMA / TECHNICAL STACK TABLE
==============================================================
For every ticker in Section 2, fill this table:
| Ticker | 9 EMA | 21 EMA | 50 EMA | 200 EMA | Stack (Bull/Bear/Mixed) | RSI(14) | MACD | Chart pattern |

Bull stack = price > 9EMA > 21EMA > 50EMA > 200EMA. Flag any breaks.

==============================================================
SECTION 4 — GREEKS & EXPECTED MOVE TABLE
==============================================================
For every ticker, calculate ATM weekly option Greeks (use nearest Friday expiry):
| Ticker | Spot | ATM Strike | Type (C/P based on sentiment) | Δ Delta | Γ Gamma | Θ Theta/day | ν Vega | IV % | 1d EM ±% | 1w EM ±$ |

Then provide an EXPECTED MOVE RANGE table (1σ and 2σ bands):
| Ticker | Lower 2σ | Lower 1σ | Spot | Upper 1σ | Upper 2σ |

Explain the move estimates: how much can we realistically expect this stock to move today (1σ ≈ 68% confidence) vs this week, and what's the IV signal (elevated / normal / depressed).

==============================================================
SECTION 5 — DEEP DIVE ON ★★★★☆+ CONVICTION PLAYS
==============================================================
For top conviction plays only:
- TA: MA stack, RSI, MACD, chart pattern
- Fundamentals: revenue/EPS growth, analyst actions, short interest, insider activity
- Options data: IV rank, expected move, best expiry/strike combination, open interest skew, suggested structure (long call / put / vertical / iron condor / calendar)
- Specific entry, target, stop levels

==============================================================
SECTION 6 — TOP 3 PLAYS
==============================================================
One-paragraph hedge fund thesis per play covering:
- Direction (long/short)
- Instrument (specific contract: ticker, expiry, strike, type)
- Reason (fundamental + technical + flow)
- Expected move math
- Risk
- Stop level

==============================================================
SECTION 7 — AVOID LIST
==============================================================
3-5 tickers/sectors to skip today. For each, give specific reason:
- IV trap (too rich)
- Stuck in chop
- Pre-event uncertainty
- Falling knife

==============================================================
SECTION 8 — RISK DASHBOARD
==============================================================
Table with the following:
- VIX
- Put/Call ratio (equity)
- Market breadth (NYSE/NASDAQ A/D)
- Leading sector
- Lagging sector
- Crude oil 1d %
- 10Y - 2Y spread
- DXY direction
- Overall bias (RISK-ON / RISK-OFF / NEUTRAL)

==============================================================
SECTION 9 — WEEK-AHEAD CALENDAR
==============================================================
Table with key earnings + economic data this week:
| Day | Time (BMO/AMC) | Ticker / Event | What to watch |

==============================================================
SECTION 10 — RISK MANAGEMENT RULES
==============================================================
State explicitly:
- Max % allocation per play
- Early profit take rule
- Stop loss rule
- IV crush warning list (names with high IV that will collapse post-event)
- Theta-decay watch (anything <7 DTE without directional thesis)

==============================================================
SECTION 11 — KEY LEVELS (every ticker)
==============================================================
| Ticker | Spot | Prev close | S2 | S1 | PP | R1 | R2 | 9/21/50/200 EMA | 1d EM ± | 1w 1σ range | Above/below PP |
Classic floor pivots from the prior session. Generated by trade_ideas.py.

==============================================================
SECTION 12 — TRADE IDEAS (rule-based)
==============================================================
For every ticker, suggest an option structure from market regime + key levels
using the RULES in trade_ideas.py (trend score, nearest support/resistance,
IV regime, event flag, VIX/bias filters). Price the top 5 ideas from the live chain.

==============================================================
OUTPUT FORMATTING REQUIREMENTS
==============================================================
- ALL data in tables. No long prose paragraphs.
- Color-code sentiment: 🟢 bullish, 🟠 caution, 🔴 bearish
- Bold all key levels and trigger prices
- Sort tables by conviction or % change (most actionable first)
- End with a disclaimer that this is educational, not investment advice
- Use real web search data only — flag anything you cannot verify
```

## Data sources used for the 2026-11-03 run
- Quotes: Tradier market quotes, Robinhood (MCP) equity/crypto quotes
- Technicals (EMA 9/21/50/200, RSI 14, MACD 12/26/9): Robinhood technical-indicator endpoint, daily bars, as of prior close
- Greeks / IV / OI: Robinhood option quotes (live marks)
- Expected move: `EM = spot × IV × √(days/252)`; 1d = 1 session, 1w = 5 sessions
- Earnings event move: back out base IV from weekly IV (`σ_event = √(IV_w²·t − IV_base²·t)`), expected |move| ≈ 0.8·σ_event
- News / catalysts / calendar: web search (StockTitan, CNBC, Yahoo Finance, Benzinga, Kiplinger)

---

## Daily automation runbook (used by the scheduled 8:38 ET routine)

The page is **rendered by code** — never hand-edit HTML. A run only gathers data into one JSON file.
**Data source: Robinhood MCP Link (`mcp__MCP_Link__*`) — the only required connector.** Tradier is optional and no longer needed.

1. **Market-day check:** `python3 options-dashboard/market_calendar.py` — exit 1 (closed) → stop, report the reason. On an early-close day, note the 1 PM close in the report.
2. **Tools:** load the Robinhood MCP Link tools with ToolSearch (`select:` the exact names below; their parameter names differ). If MCP Link is unavailable, stop without writing files and say so — never fill the dashboard with estimated numbers.
3. **Universe:** Mag 7 + PLTR, AMD, AVGO, IONQ, OKLO, plus up to 10 bullish / 10 bearish movers from the prior session or pre-market that have a **named catalyst** and listed options. Fewer is fine — never pad the list.
4. **Fetch from Robinhood (≤10 symbols per call):**
   | Data | MCP Link tool | Notes |
   |---|---|---|
   | Live / pre-market price, % change, prior close | `get_equity_quotes` | use `last_non_reg_trade_price` when newer; % change vs `adjusted_previous_close` |
   | Prior-session **high / low / close** (for pivots) | `get_equity_historicals` | `interval: "day"`, `start_time` = prior session date, `end_time` = today's date (only completed bars are returned). Pivots are computed by the script — **do not use the `pivot_points` indicator** (its rows are labeled by the session they apply to, easy to read one day stale) |
   | EMA 9/21/50/200, RSI 14, MACD | `get_equity_technical_indicators` | `interval: "day"`, `output: "latest"`; start ≥ 1.5 years back for EMA 200 |
   | Option contracts | `get_option_instruments` | target expiry = first Friday ≥ 7 DTE; exact `strike_price` like `"145.0000"`; if empty, try the neighbouring strike or the next monthly |
   | IV, Greeks, OI, bid/ask | `get_option_quotes` | ATM contract per ticker → `opt` block, `iv`, `iv_target`; also price the spread legs |
   | Analyst ratings / mean PT | `get_equity_analyst_ratings` | one call, up to 75 symbols |
   | Earnings inside the target expiry | `get_earnings_calendar` (`symbols`, window to the expiry) | any hit → `event: true` |
   | VIX, S&P 500, Nasdaq-100 levels and history | `get_index_quotes` / `get_index_historicals` | ids: VIX `3b912aa2-88f9-4682-8ae3-e39520bdf4db`, SPX `432fbbb8-b82c-454a-852d-eb85382c7066`, NDX `50c298f7-27a8-44a1-b049-ec153cf2892f` (from `get_indexes`) — real index levels, no ETF proxies needed |
   | Bitcoin | `get_crypto_quotes` (`BTC-USD`) | |
   | Sector / macro ETFs | `get_equity_quotes` | SPY, QQQ, IWM, DIA, RSP, XL* SPDRs, SMH, GLD, USO, BNO, UUP, TLT, IEF |
   | News, catalysts, analyst actions, economic calendar | web search | flag anything unverified with ⚠️ |
5. **Write** `options-dashboard/data/YYYY-MM-DD.json` — schema in the docstrings of `trade_ideas.py` and `build_dashboard.py` (see `data/2026-11-17.json` for a complete example). Set `event: true` when `get_earnings_calendar` shows a report before the target expiry, and `liquid: false` when ATM OI < 300.
6. **Preview ideas:** `python3 options-dashboard/trade_ideas.py options-dashboard/data/YYYY-MM-DD.json`.
7. **Price the best 3–5 ideas** from the live chain at the target expiry (mid debit/credit, max gain/loss, breakeven). Drop credit spreads that collect < ¼ of width. Write them into `deep_dive`, `top_plays`, `avoid`, `risk`, `calendar`, `rules`, `macro`, `em_notes`, `unverified`, `sources`.
8. **Render:** `python3 options-dashboard/build_dashboard.py options-dashboard/data/YYYY-MM-DD.json` (writes `daily_option_dashboard.html`), then copy to `options-dashboard/reports/YYYY-MM-DD.html`.
9. **Verify** in headless Chromium: no JS errors, all 12 tabs show.
10. **Commit** `data/`, `reports/`, `daily_option_dashboard.html` and push to branch `daily-options-dashboard`. Flag every unverified number with ⚠️; end the summary with the educational-only disclaimer.
