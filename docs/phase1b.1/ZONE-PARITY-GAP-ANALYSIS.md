# Sabo zone parity — gap analysis (Phase 1B.1)

**Date:** 2026-11-22  
**Context:** Platform chart migration **PASS** (indices + 10 EQ pilot). Trading workflow **not** at parity.

---

## What works

| Capability | Path |
|------------|------|
| Intraday charts | Timescale → Redis → `GET /api/board/chart` (`chartSource: Platform`) |
| Historical backfill | `PlatformHistoryBackfillService`, m.Stock |
| UI chart | TradingView, platformFaithful candles |

---

## What is broken (observed)

| Symptom | Example |
|---------|---------|
| Zone ladder zeros | `zonesVerified: false` → `b2…s2: 0` on `/api/board` |
| Chart zones zeros | Platform `ChartResponse` always `b2…s2: 0` |
| zone-health | `verifiedCount: 1`, `failedCount: 69`, `oracleHealthy: false` |
| Pressure rails empty | `symbolBoardPriceReady` rejects `FallbackClose` for equities |
| Marks misleading | `mark` may compute while published zones are zeroed |

---

## Root cause chain

```text
LoadZoneDayCandlesAsync (Dhan daily | broker daily)
    → ZoneOhlcConsistency.BuildFromSessions + Verify
    → FAIL (missing today open, awaiting-history, oracle-mismatch, off-scale)
    → zonesVerified = false
    → ToSnapshot zeroes b2,b1,s,s1,s2
    → UI chartZoneLevels → no TV lines
```

**Not broken:** `NiftyZoneFormula.cs` (B1/B2/S/S1/S2, Mark, IsTightRange).

**Not used for zones today:** Timescale intraday backfill (Platform Phase 1A.1 / 1B).

---

## Legacy vs Platform (same app)

| | Legacy chart plane | Platform chart plane |
|--|-------------------|----------------------|
| Candles | `MockMarketService.ChartAsync` | `RedisTimescaleChartHistoryProvider` |
| Zones on chart API | From `ToSnapshot` in chart build | **Hard-coded 0** |
| Board zones | `MockMarketService.Snapshot()` | **Same** (still broken when verify fails) |

---

## Phase 1B.1 fixes (summary)

| P | Fix |
|---|-----|
| P0 | Recover daily OHLC verify for indices + pilot EQ |
| P0 | Merge board zones into Platform chart response + Redis warm |
| P1 | Rails: quote quality parity for post-close |
| P1 | Header chips bind verified zone ladder |

---

## PASS anchors

```text
NIFTY, RELIANCE, ICICIBANK
```

Price + B2/B1/S/S1/S2 + mark + pressure rails + Platform chart with overlay lines.

---

## Deferred

- Phase 1C — remaining Nifty 50
- Platform `day` candles as zone input (1A.1b) unless broker path insufficient