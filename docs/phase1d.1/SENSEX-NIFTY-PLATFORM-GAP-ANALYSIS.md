# SENSEX vs NIFTY — Platform path gap analysis

**Date:** 2026-11-23 · **Audit only** (no implementation in this doc).

**Question:** Can SENSEX match NIFTY for chart, completeness gate, backfill, zones, and parity **without** architecture redesign?

---

## G. Verdict

| | |
|--|--|
| **PASS/FAIL** | **PASS** — same architecture (Redis → Timescale → completeness gate → chart API) can serve SENSEX once **historical 5m ingest exists in Timescale** and **PlatformSymbols** includes SENSEX. |
| **Blocker class** | **Data ingest / onboarding** (Phase 1A.2 backlog), not chart routing design. |

---

## A. Current NIFTY flow (proven tonight)

| Layer | NIFTY |
|-------|-------|
| **Board mapping** | Exchange **NSE** · token **26000** · quotes `NSE:NIFTY` |
| **Dhan index** | `DhanIndexMap` securityId **13** · segment `IDX_I` |
| **Platform membership** | **`PlatformCandlePipeline.PlatformSymbols`** ✓ |
| **Worker** | `MarketDataWorker` persists candles for PlatformSymbols |
| **Historical backfill** | m.Stock **NSE** · `PlatformHistoryBackfillService` · source `mstock-historical` |
| **Timescale** | 75/75 bars (5m, last session) |
| **Completeness** | `Pass` · `platformTrusted: true` |
| **Chart read** | `ChartDataPlaneChartHistoryProvider` → Platform (completeness PASS) → `RedisTimescaleChartHistoryProvider` |
| **Chart API** | `chartSource=Platform` · ~80 candles · last ≈ session close |
| **Zones** | `zonesVerified=true` · `zoneSource=dhan-daily` · formula matches board |
| **UI** | Index tab · header parity path same as other NSE indices |

**Key files:** `IndexUniverse.cs` · `DhanIndexMap.cs` · `PlatformCandlePipeline.cs` · `PlatformHistoryBackfillService.cs` · `ChartDataPlaneChartHistoryProvider.cs` · `PlatformChartCompletenessService.cs` · `MockMarketService` (zones) · `app.component.ts`

---

## B. Current SENSEX flow (live snapshot 2026-11-23)

| Layer | SENSEX |
|-------|--------|
| **Board mapping** | Exchange **BSE** · token **999901** (fallback **1**) · quotes `BSE:SENSEX`, `BSE:SENSEX 50` |
| **Dhan index** | securityId **51** · segment `IDX_I` (not BSE equity scrip) |
| **Platform membership** | **Not** in `PlatformSymbols` |
| **Worker** | **No** Timescale writes for SENSEX |
| **Historical backfill** | Script **calls** SENSEX in `backfill-closed-session-5m.ps1`, but m.Stock returns **HTTP 400 / 0 candles** for tokens 999901, 1 |
| **Timescale** | **0** rows · `0/75` completeness |
| **Completeness** | `Fail` · `platformTrusted: false` |
| **Chart read** | Completeness **FAIL** → Legacy path · tonight: **`chartSource=Dhan`**, **0 candles** (legacy also empty) |
| **Zones** | `zonesVerified=true` · **`zoneSource=archive`** (not `dhan-daily` like NIFTY) |
| **UI** | Tab present · **no chart parity** without candle tail |

**Documented backlog:** `docs/phases/PHASE-1A.2-BSE-PLATFORM-HISTORY.md` · `PHASE-EXECUTION-LOG` (SENSEX out of 1A.1 scope).

---

## C. Exact gaps

| # | Gap | NIFTY | SENSEX |
|---|-----|-------|--------|
| 1 | **`PlatformSymbols`** | Included | **Missing** |
| 2 | **`PlatformChartSeedDefaults`** | Included | **Missing** |
| 3 | **`GET .../audit/indices`** | Lists 4 NSE indices only | **SENSEX not in audit list** (per-symbol API works) |
| 4 | **m.Stock historical 5m** | Works (NSE tokens) | **Fails** (BSE tokens) |
| 5 | **Timescale `candles` rows** | 75/75 | **0** |
| 6 | **Completeness gate** | PASS → Platform chart | FAIL → Legacy |
| 7 | **Chart source** | Platform | Dhan/Legacy empty |
| 8 | **Zone source** | `dhan-daily` | **`archive`** |
| 9 | **Oracle** | NIFTY (NSE) | SENSEX (BSE) — OK |
| 10 | **Session model** | `ChartSessionCompleteness` NSE cash 75×5m | Same **expected 75** (BSE hours assumed aligned; validate once ingest works) |

**Not a gap:** B2/B1/S formula (`NiftyZoneFormula` + `ZoneOhlcConsistency`) — same engine; SENSEX can verify when OHLC source is stable.

---

## D. Files needing change (smallest safe set)

| Priority | File | Change |
|----------|------|--------|
| P0 | `PlatformHistoryBackfillService.cs` (+ loader) | **Ingest path:** when m.Stock BSE returns 0, upsert from **Dhan intraday** (`DhanIndexMap` id 51) into Timescale with source `dhan-historical` (mirror 1A.1 dual-ingest decision). **Or** fix broker BSE token with vendor truth. |
| P0 | Ops / broker | Prove **correct BSE index token** with m.Stock support (replace 999901/1 if wrong). |
| P1 | `PlatformCandlePipeline.cs` | Add **`SENSEX`** to `PlatformSymbols` + demo anchor (worker + pipeline parity). |
| P1 | `PlatformChartSeedDefaults.cs` | Optional seed row for SENSEX (dev only). |
| P1 | `PlatformChartCompletenessController.cs` | Include SENSEX in `audit/indices` (extend symbol list or derive from index universe). |
| P2 | `docs/phase1a.1/BACKFILL-RUNBOOK.md` | Document SENSEX run + expected `dhan-historical` / `mstock-historical`. |
| P2 | Tests | One integration test: SENSEX completeness PASS after fixture backfill (mirror NIFTY gate tests). |

**Do not change:** `ChartDataPlaneChartHistoryProvider` routing logic · `NiftyZoneFormula` · NIFTY tokens · Redis/SignalR design (per frozen scope).

---

## E. Ordered implementation checklist

1. **Broker proof** — With OTP, call m.Stock historical for SENSEX; capture working exchange/token; log in `PHASE-1A.2` evidence.
2. **Backfill** — Implement **one** working ingest (m.Stock **or** Dhan) → Timescale PK `(symbol, interval, bar_time)`.
3. **Verify SQL** — `COUNT(*)` for `SENSEX` × `5minute` last IST session → **≥75** (≥95%).
4. **Add `SENSEX` to `PlatformSymbols`** — redeploy worker; confirm live bars append (out of scope until live-feed gate).
5. **API checks** — `chart-completeness/SENSEX` Pass · `board/chart/SENSEX` `chartSource=Platform`.
6. **Zones** — Re-prime daily OHLC; target `zoneSource=dhan-daily` + `zonesVerified=true` (same as NIFTY).
7. **Verification** — `verify-market-open.ps1` SENSEX row PASS (chart, completeness, zones, parity).
8. **Sign-off** — Update `PHASE-EXECUTION-LOG` · close 1A.2 backlog item.

---

## F. Estimated effort

| Track | Effort | Risk |
|-------|--------|------|
| **Dhan historical → Timescale only** (no m.Stock BSE fix) | **0.5–1 day** | Low if Dhan 5m API stable for id 51 |
| **m.Stock BSE token fix + existing backfill** | **1–2 days** | Medium (broker API dependency) |
| **+ PlatformSymbols + audit + tests** | **+0.5 day** | Low |
| **Live worker candles (post signoff)** | Separate live-feed gate | Not in this task |

---

## Trace diagrams (summary)

```text
NIFTY Chart (Platform plane ON):
  UI → GET /api/board/chart/NIFTY
     → ChartDataPlaneChartHistoryProvider
     → Completeness 75/75 PASS
     → RedisTimescaleChartHistoryProvider → Timescale (mstock-historical + worker)
     → chartSource=Platform

SENSEX Chart (today):
  UI → GET /api/board/chart/SENSEX
     → Completeness 0/75 FAIL
     → LegacyCompositeChartHistoryProvider → Dhan (0 bars tonight)
     → chartSource=Dhan, candles=0
```

```text
Zones:
  NIFTY:  Dhan daily → ZoneOhlcConsistency → board (dhan-daily)
  SENSEX: archive / partial Dhan → board (archive) — zones math OK, source differs
```

---

## References

- `backend/Broker/IndexUniverse.cs` (BSE, 999901, ChartExchanges)
- `backend/Broker/DhanIndexMap.cs` (SENSEX = 51)
- `backend/Services/MarketData/PlatformCandlePipeline.cs` (PlatformSymbols)
- `scripts/backfill-closed-session-5m.ps1` (includes SENSEX in loop)
- `docs/phases/PHASE-1A.2-BSE-PLATFORM-HISTORY.md`