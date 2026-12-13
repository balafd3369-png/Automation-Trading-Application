# Golden validation plan — Day 1 design

**Execution engine:** Day 2+ tests (not required Day 1).  
**Fixtures:** `tests/golden/*.json`, `docs/baseline/Golden-Candles/*.json`

---

## Goals

1. Detect **wrong OHLC** before Redis/Timescale writes  
2. Compare **API snapshots** across releases (regression)  
3. Align **tick builder** with broker session rules

---

## Inputs

| Source | Use |
|--------|-----|
| `tests/golden/nifty-partial-candle.json` | Tick → `IntradayTickBuilder.BuildBars` |
| `tests/golden/nifty-market-close.json` | Session boundary |
| `tests/golden/nifty-full-session.json` | Bar shape reference |
| `docs/baseline/Golden-Candles/{SYMBOL}-{1m\|5m\|15m}.json` | API snapshot baselines (Phase 0.5) |

---

## Comparison rules

| Check | Rule | Tolerance |
|-------|------|-----------|
| Snapshot exists | File parseable JSON | strict |
| Candle count | `candles.length` vs expected | **0** in Phase 0.5 baseline documented; future ≥ session minimum |
| Timestamps | Monotonic, session window 09:15–15:30 IST | `NseCashSession` |
| OHLC validity | High ≥ max(O,C), Low ≤ min(O,C), O/C > 0 | strict |
| OHLC vs golden | Per-bar compare | **±0.05** index points or **±0.02%** of LTP (pick one in Day 2 tests) |
| Last / LTP | `last` vs board LTP if probe attached | §5.5 parity docs |
| Provider tag | `chartSource` recorded | informational only in 0.5 |

---

## Validator phases

| Phase | Validator |
|-------|-----------|
| Day 1 | **Plan only** (this doc) |
| Day 2 | Xunit: load `nifty-partial-candle.json` → `BuildBars` |
| Day 3 | Compare API snapshot to golden file on **Legacy** (no drift expectation) |
| Day 4 | Worker output must match golden builder rules before Redis write |

---

## FAIL actions

- Builder: fix `IntradayTickBuilder` / worker merge  
- Do **not** scale or “fix” empty Dhan responses in validator (record only)

---

## Sign-off link

`docs/PRODUCTION-SLO.md` — candle correctness = top operational risk.