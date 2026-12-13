# Holiday calendar validation — 2026-11-24

**Investigation:** Phase 1D.1 live candle blocker (`worker_candle_builds_total = 0` while `market_ticks_total` rises).

## Audit — holiday sources

| Source | Role |
|--------|------|
| `backend/data/nse-trading-holidays.json` | Loaded at runtime by `NseCashSession.LoadHolidays()` |
| `frontend/src/app/core/nse-trading-holidays.ts` | Mirror for chart UI (`isNseTradingHoliday`) |
| `NseCashSession` | `IsTradingDay` → gates `IsLiveIntradayWindowNow()` → `IntradayTickBuilder` / worker candle path |

**Why `2026-11-24` is present:** Listed as item **14** in the 2026 equity holiday set shipped in commit `407bca0` (`release: Trade With Beast v1`). No separate in-repo note beyond the JSON/TS pair and comment *“Keep in sync with backend/data/nse-trading-holidays.json”*. Backend and frontend lists are **aligned** (both include `2026-11-24`).

**Official exchange evidence (2026-11-24 = trading holiday):**

- **BSE** Notice **20251212-8** (12 Dec 2025): *Trading Holidays for the Calendar Year 2026* — **24-Nov-26 (Tuesday) — Prakash Gurpurb Sri Guru Nanak Dev**.
- **NSE** Circular **NSE/COM/71784** (15 Dec 2025): 2026 calendar — **November 24, 2026 — Prakash Gurpurb Sri Guru Nanak Dev** (cash morning closed).
- Press coverage (e.g. Moneycontrol, NDTV, Times of India, 24 Nov 2026): NSE/BSE closed for Guru Nanak Jayanti; trading resumes **25 Nov 2026**.

## Truth determination

| Question | Answer |
|----------|--------|
| Is 2026-11-24 a trading day? | **No** — official NSE/BSE cash holiday |
| Is repo calendar wrong? | **No** — matches BSE/NSE 2026 calendars |
| Should worker build intraday candles today? | **No** — by design (`IsLiveIntradayWindowNow()` is false on holidays) |

Ticks may still increment (`market_ticks_total`) if the broker WebSocket delivers messages; candle builds correctly stay at **0**.

## Fix applied

**None.** Removing `2026-11-24` would be **incorrect** and would violate exchange session rules.

## Metrics (2026-11-24 ~11:48+ IST)

| Metric | Value |
|--------|------|
| `market_ticks_total` | 7371+ |
| `worker_candle_builds_total` | 0 |
| NIFTY 5m bars (2026-11-24 session, Timescale `candles`) | 0 |
| BANKNIFTY 5m bars (same) | 0 |

## Signoff implication

- **Stage 2 “live candles today” PASS is N/A** on 2026-11-24.
- Use **`NseCashSession.LastTradedSessionDate()`** (2026-11-23) for chart/completeness checks on holidays, or resume open signoff **2026-11-25** (first session after Guru Nanak Jayanti).

## Verdict

| Item | Result |
|------|--------|
| Root cause of zero builds | Correct holiday gating, not bad calendar data |
| Calendar fix required | **No** |
| Can Platform generate **live cash** candles on 2026-11-24? | **FAIL (expected)** — market closed |