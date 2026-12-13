# Phase 1D.1 Stage 1 — gate evidence (2026-11-23, NSE cash session)

**Config:** `PlatformEquityLiveMaxSymbols=3` (RELIANCE, TCS, INFY)  
**Collector:** Agent C automation (`collect-phase1d1-gates.ps1` + `signalr-fanout.mjs`)

## Metrics (T1)

- `market_ticks_total` = 1300+
- `worker_candle_builds_total` = 3897+
- `market_feed_freshness_seconds` ≈ 0.25

## SQL 1A — T0 → T1

| symbol | interval | T0 latest_bucket (UTC) | T1 latest_bucket (UTC) | T0 bars | T1 bars |
|--------|----------|------------------------|------------------------|---------|---------|
| RELIANCE | minute | 09:44 | **09:46** | 6 | **8** |
| RELIANCE | 5minute | 09:40 | **09:45** | 2 | **3** |
| RELIANCE | 15minute | 09:30 | **09:45** | 1 | **2** |
| TCS | (same pattern) | | | | |
| INFY | (same pattern) | | | | |

**PASS:** 9 rows today at T0 and T1; buckets and `bars_today` advanced.

## SQL 1B

All 9 tail rows: `source = mstock-worker`. Example close move: RELIANCE 5m **1352.6 → 1353.1**.

## API (5minute fast, T1)

| sym | chartSource | tail (UTC) | close |
|-----|-------------|------------|-------|
| RELIANCE | Platform | 2026-11-23 09:45 | 1353.1 |
| TCS | Platform | 2026-11-23 09:45 | 2454.3 |
| INFY | Platform | 2026-11-23 09:45 | 1104.4 |

## Redis `chart:{SYM}:5minute:full` — payloadSha16

| Key | T0 (15:14 IST) | T1 (15:17 IST) | PASS |
|-----|----------------|----------------|------|
| RELIANCE | 7C5B25A04B905A32 | **82EB9F1B4805A481** | ✅ |
| TCS | AC7DA87A7B1C98FA | **549A31ADA7C29981** | ✅ |
| INFY | B5BBB2940E4D2D38 | **4C87BE138A518E3A** | ✅ |

## SignalR `CandleUpdated` (45s, 5minute, 1 client)

| Symbol | messages | PASS |
|--------|----------|------|
| RELIANCE | 4 | ✅ |
| TCS | 4 | ✅ |
| INFY | 4 | ✅ |

## Verdict

**Stage 1 (max symbols = 3): PASS** — all five template gates satisfied.  
**1D.2 OPEN:** browser refresh / ChartHub UI merge not required for this PASS.