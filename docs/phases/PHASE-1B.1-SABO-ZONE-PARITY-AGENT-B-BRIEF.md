# Agent B — Phase 1B.1: Sabo Zone Parity

**Prerequisite:** Read `PHASE-1B.1-SABO-ZONE-PARITY-AGENT-A-BRIEF.md`  
**Goal:** Implement P0 → P1 in order. **Do not** expand Nifty-50 universe in this PR.

---

## Task 1 (P0) — Zone verification recovery

**Symptom:** `GET /api/board/zone-health` → `verifiedCount ≈ 1`, `failedCount ≈ 69`, rows `awaiting-history` / `zonesVerified: false`.

**Files (primary):**

| File | Action |
|------|--------|
| `Services/MockMarketService.cs` | `LoadZoneDayCandlesAsync`, `ApplyHistory`, `PrimeBrokerZoneHistoryAsync`, `PrimeIndexZonesFromDhanAsync`, `DeferredEquityZonePrimeAsync`, `NotifyBrokerSessionEstablished` |
| `Services/ZoneOhlcConsistency.cs` | Verify failures — log reason; no formula change |
| `Services/ZoneDailyVerificationHostedService.cs` | Ensure startup `fullPass` runs after broker session |
| `Broker/MStockAuthClient.cs` | `GetDayCandlesAsync` for indices + pilot EQ tokens |
| `Broker/IndexUniverse.cs` | Equity tokens from Phase 1B resolver |

**Acceptance:**

- After `start-app.ps1` + m.Stock OTP (+ Dhan active if configured), within **~3 min** cash session (or **immediate** if Dhan daily available):
  - **NIFTY** `zonesVerified: true`, non-zero `b2…s2`, `zoneSource` ∈ `dhan-daily` \| `broker` \| `archive`
  - **RELIANCE**, **ICICIBANK** same
- `oracleHealthy: true` when NIFTY verified
- `zone-health` verified count trends toward full board (indices + pilot first; catalog equities may lag)

**Investigation hooks:**

```powershell
Invoke-RestMethod http://127.0.0.1:45211/api/board/zone-health | ConvertTo-Json -Depth 4
Invoke-RestMethod http://127.0.0.1:45211/api/board | % { $_.symbols | ? name -eq 'NIFTY' }
```

**Tests to add/extend:**

- `BoardZoneAlignmentTests`, `ZoneOhlcConsistency` verify paths
- Integration: board symbol has `zonesVerified` when mocked daily candles supplied

---

## Task 2 (P0) — Platform chart zone merge

**Symptom:** Platform `ChartResponse` always `b2…s2 = 0` (`RedisTimescaleChartHistoryProvider`, `PlatformChartCacheWarmer`).

**Preferred design:** Single merge helper used by provider **and** cache warmer.

```text
ChartDataPlaneChartHistoryProvider or new ChartZoneMergeDecorator
  → after Platform candles loaded
  → attach zones from MockMarketService.Snapshot() row for symbol
  → only if zonesVerified
```

| File | Action |
|------|--------|
| `Services/MarketData/RedisTimescaleChartHistoryProvider.cs` | Merge zones before Redis `SetAsync` |
| `Services/MarketData/PlatformChartCacheWarmer.cs` | Same merge on warm |
| Optional: `Controllers/BoardController.cs` | Last-resort merge if provider not injected with market service |

**Acceptance:**

```powershell
$r = Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full'
# $r.chartSource -eq 'Platform'
# $r.b1 -gt 0 -and $r.b2 -gt 0 -and $r.s1 -gt 0 -and $r.s2 -gt 0
```

Re-warm Redis for pilot symbols after code deploy (`backfill` optional — merge on read is enough for PASS).

**Tests:**

- Unit: merge copies board fields when verified, zeros when not
- Integration: `GetChart_for_nifty_returns_candles_and_zone_lines` passes with `Chart:DataPlane=Platform` in test factory

---

## Task 3 (P1) — Pressure rails parity

**Symptom:** Rails empty while `counts.buying > 0`; equities use `quoteQuality: FallbackClose` off session.

| File | Action |
|------|--------|
| `frontend/src/app/core/trading-ui.util.ts` | `symbolBoardPriceReady` — allow `VerifiedClose` + `FallbackClose` when `zonesVerified` and `last > 0` (align `docs/QUOTE-QUALITY-TESTS.md`) |
| Optional backend | `QuoteSourceResolver` — prefer `VerifiedClose` when daily history loaded |

**Acceptance:**

- On weekend/post-close: stocks with verified zones and mark **BUYING** appear in **Buying Pressure** (if mark rules say so)
- Indices still excluded from rails (`!isIndex`)

**Tests:** `trading-ui.util` / existing quote-quality specs updated

---

## Task 4 (P1) — Header parity

**Symptom:** Chips show 0 when `zonesVerified` false (correct) but must show full ladder when verified.

| File | Action |
|------|--------|
| `frontend/src/app/app.component.ts` | Confirm `chartZoneLevels` uses board; no regression |
| Templates | Index/stock/option headers bind `b2…s2` from board row |

**Acceptance:** Visual + API parity for sample three symbols (screenshot or checklist).

---

## Task 5 — Docs

| Doc | Content |
|-----|---------|
| `docs/phase1b.1/BACKFILL-RUNBOOK.md` | Optional: zone prime runbook (OTP, zone-health poll) |
| Update `docs/PHASE-EXECUTION-LOG.md` | Agent B commit note when tasks 1–2 land |

---

## Out of scope for Agent B

- Timescale `day` interval as zone source (unless Task 1 blocked — propose as 1B.1b)
- Phase 1C symbol expansion
- Changing `NiftyZoneFormula`

---

## Suggested commit order

1. Task 1 (zone verify) — backend only  
2. Task 2 (chart merge) — backend + re-read Redis  
3. Task 3 + 4 — frontend  
4. Tests + Agent C handoff  