# Agent A — Phase 1B.1: Sabo Zone Parity

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Platform chart migration **PASS** for indices + Phase 1B pilot (10 EQ × intraday history).  
**Blocks:** Full Nifty-50 expansion (Phase 1C) and **trading-workflow PASS** on 1B until this closes.

**Goal:** Restore **business parity** for the Sabo zone engine and pressure boards while **`Chart:DataPlane=Platform`** remains the chart read path.

**తెలుగు:** చార్ట్ వచ్చింది — ఇప్పుడు B1/B2/S/S1/S2 మరియు BUYING/SELLING రెయిల్స్ తిరిగి రావాలి.

---

## Problem statement

Platform intraday history (Timescale → Redis → `/api/board/chart`) is **working**. The product differentiator — **zone lines, mark classification, and side boards** — is **not**:

```text
zonesVerified: false  →  published b2/b1/s/s1/s2 = 0
Platform ChartResponse → zone fields always 0
Pressure rails → symbolBoardPriceReady excludes FallbackClose
```

Formulas are **unchanged** (`backend/Formulas/NiftyZoneFormula.cs`). Failure is **daily OHLC ingest + verify** (`MockMarketService.LoadZoneDayCandlesAsync` → `ZoneOhlcConsistency.Verify`) and **API/UI merge gaps**, not missing math.

---

## Objective

```text
Broker/Dhan daily OHLC (+ today open)
  → ZoneOhlcConsistency.Verify
  → MockMarketService.ToSnapshot (zonesVerified=true)
  → GET /api/board (cards + counts + marks)
  → GET /api/board/chart (Platform candles + board zones)
  → UI header chips + TV zone lines + Buying/Selling/Range rails
```

**Rule:** Zone engine stays on **`MockMarketService` / board plane** — **not** derived from Timescale intraday alone (optional **day** aggregation is P2).

---

## Scope — In

| Priority | Area | PASS signal |
|----------|------|-------------|
| **P0** | **Zone verification recovery** | `GET /api/board/zone-health`: `verifiedCount` ≈ board size; NIFTY oracle healthy; pilot 10 + four indices verified on cash session (or documented weekend exception) |
| **P0** | **Platform chart zone merge** | `GET /api/board/chart/{sym}` with Platform: non-zero `b2…s2` when board has `zonesVerified` (Redis warm includes zones) |
| **P1** | **Pressure rails** | Buying / Selling / Range Bound panels populate for stocks with verified zones + valid mark (weekend `VerifiedClose` / `FallbackClose` parity with legacy) |
| **P1** | **Header parity** | Index + stock (+ option underlying where applicable): price + B2, B1, S, S1, S2 + mark when `zonesVerified` |

### Verification sample (minimum)

```text
NIFTY, RELIANCE, ICICIBANK
```

### Extended (Agent C full matrix)

```text
NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY
PHASE_1B_PILOT_SYMBOLS (10)
```

---

## Scope — Out

| Item | Track |
|------|--------|
| Phase 1C — full Nifty 50 backfill | After 1B.1 PASS |
| Platform **daily** backfill as zone source only | 1A.1b backlog unless P2 opts in |
| SENSEX / BSE zone oracle | 1A.2 |
| New zone formulas / indicators | Never in this phase |
| Replacing Dhan daily for zone inputs | Only if broker path proves insufficient (document) |

---

## Architecture (locked)

| Layer | Owner | Notes |
|-------|--------|------|
| Sabo math | `NiftyZoneFormula` | No changes except tests |
| Inputs | `ZoneOhlcConsistency`, `ZoneOhlcArchiveStore` | `zone-ohlc-archive.json` |
| Board | `MockMarketService` | `Snapshot()`, `ApplyHistory`, `RunZoneConsistencyPassAsync` |
| Chart candles | `RedisTimescaleChartHistoryProvider` | Platform |
| Chart zones | **New:** merge from board snapshot in 1B.1 | Decorator or `BoardController` |
| UI rails | `app.component.ts` + `trading-ui.util.ts` | `symbolBoardPriceReady` |

---

## PASS criteria (product)

For **NIFTY**, **RELIANCE**, **ICICIBANK** on a representative session:

1. UI shows **last**, **B2, B1, S, S1, S2**, and **BUYING | SELLING | RANGE BOUND**.
2. Chart overlay draws five zone lines (board is source of truth).
3. **Buying Pressure**, **Selling Pressure**, **Range Bound** rails are non-empty when marks match (not index-only junk).
4. Platform charts still load (`chartSource: Platform`, candles non-empty).
5. `zone-health`: failed count not dominated by `awaiting-history` for sample symbols.

---

## Agent routing

| Agent | Deliverable |
|-------|-------------|
| **A** | This brief + `docs/phase1b.1/ZONE-PARITY-GAP-ANALYSIS.md` (root cause one-pager) |
| **B** | P0/P1 implementation per `PHASE-1B.1-SABO-ZONE-PARITY-AGENT-B-BRIEF.md` |
| **C** | `docs/phase1b.1/AGENT-C-CHECKLIST.md` → sign-off in `PHASE-EXECUTION-LOG.md` |

---

## References

- Gap analysis (Cursor): board `zonesVerified`, Platform chart zeros, `symbolBoardPriceReady`
- `GET /api/board`, `GET /api/board/zone-health`, `GET /api/board/chart/{name}`
- `docs/QUOTE-QUALITY-TESTS.md` (weekend close qualities)