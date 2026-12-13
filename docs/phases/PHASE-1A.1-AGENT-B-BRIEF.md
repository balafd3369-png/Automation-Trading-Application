# Agent B — Phase 1A.1: Platform historical data (implementation)

**Read:** `PHASE-1A.1-PLATFORM-HISTORY-STRATEGY.md`, `day0.6/NIFTY-PLATFORM-CANDLE-PROVENANCE.md`, `day3/PLATFORM-DATA-PLANE.md`  
**Verifier:** `docs/phase1a.1/AGENT-C-CHECKLIST.md`  
**Rule:** Three deliverables only — **backfill**, **production gates**, **UI badge**. No MIDCPNIFTY / symbol expansion in this phase.

**Goal:** After backfill + prod profile, a **Saturday NIFTY 5m** chart shows the **last real market session** (broker-faithful bars in Timescale), not new `demo-worker` or unfiltered `seed` bars.

---

## Scope — In

| # | Deliverable | Summary |
|---|-------------|---------|
| 1 | **PlatformHistoryBackfillService** | m.Stock historical → Timescale (`source=mstock-historical`); Dhan fallback (`source=dhan-historical`); Redis invalidate/warm |
| 2 | **Production safety gates** | `PlatformWorkerDemoTicks=false` in Production; exclude `seed` / `demo-worker` from production-facing Platform chart reads |
| 3 | **UI transparency** | **DEMO DATA** badge when response indicates synthetic sources; no badge for mstock-historical / mstock-worker / dhan-historical only |

## Scope — Out

| Item | Reason |
|------|--------|
| MIDCPNIFTY, Nifty 50 | After 1A.1 Agent C PASS |
| Chart API calling broker on read | Forbidden by strategy |
| Redis key format change | Frozen |
| Full 2y backfill for all symbols in one PR | NIFTY + BANKNIFTY + FINNIFTY minimum for C; script supports full index list |

---

## Task 1 — Historical backfill service

### 1.1 `PlatformHistoryBackfillService`

Add hosted service and/or CLI entry (mirror `PlatformChartSeedRunner` pattern in `Program.cs`):

```text
--backfill-platform-history [--symbol NIFTY] [--interval 5minute] [--from YYYY-MM-DD] [--to YYYY-MM-DD]
```

**Responsibilities:**

1. Resolve symbol → m.Stock exchange + instrument token (`IndexUniverse`).
2. Map chart interval → m.Stock historical interval string (`minute`, `5minute`, `15minute` — reuse `MStockAuthClient.GetCandlesAsync` mapping).
3. Fetch candles in IST session chunks (respect API limits; 2y window per approved retention).
4. Upsert via `TimescaleCandleStore` / `ICandleStore` with **`Source = "mstock-historical"`**.
5. On empty/failed m.Stock chunk: call Dhan historical (`DhanReferenceFeed` or thin adapter) with **`Source = "dhan-historical"`** for same bars only.
6. **Merge policy:** Do not overwrite existing row if `source = mstock-worker` for same `(symbol, interval, bar_time)` unless row is synthetic (`seed`, `demo-worker`) — prefer broker historical over synthetic.
7. After symbol batch: invalidate or warm Redis (`RedisChartSeriesCache`) for `fast` / `mid` / `full` depths.

**Suggested files:**

| File | Action |
|------|--------|
| `Services/MarketData/PlatformHistoryBackfillService.cs` | New — core orchestration |
| `Services/MarketData/IPlatformHistoricalIngest.cs` | Optional — `MStockHistoricalIngest`, `DhanHistoricalIngest` |
| `Services/MarketData/PlatformHistoryBackfillRunner.cs` | CLI host bootstrap (like seed runner) |
| `scripts/backfill-platform-history.ps1` | Operator wrapper |
| `docs/phase1a.1/BACKFILL-RUNBOOK.md` | One-page run + verify SQL |

**Constants (document in BACKFILL-RUNBOOK):**

```text
PlatformSources.HistoricalMStock = "mstock-historical"
PlatformSources.HistoricalDhan   = "dhan-historical"
PlatformSources.LiveWorker       = "mstock-worker"
PlatformSources.Demo             = "demo-worker"
PlatformSources.Seed             = "seed"
```

### 1.2 Initial symbol set (Agent C minimum)

Backfill at least:

- `NIFTY`, `BANKNIFTY`, `FINNIFTY`
- Intervals: `minute`, `5minute`, `15minute`
- Range: through **last NSE cash session close** (Friday when verifying on weekend)

### 1.3 Tests

Add `PlatformHistoryBackfillTests.cs` (or extend integration tests):

- Mock ingest returns bars → upsert sets `source` correctly.
- Dhan fallback invoked when m.Stock returns zero rows (mock).
- Merge policy: `mstock-worker` bar not replaced by historical fetch for same timestamp (case table in test).

---

## Task 2 — Production safety gates

### 2.1 Configuration

| File | Setting |
|------|---------|
| `appsettings.Development.json` | `Chart:PlatformWorkerDemoTicks: true` (keep) |
| `appsettings.Production.json` | Add `Chart` section: `DataPlane: Platform` (when prod cutover ready), **`PlatformWorkerDemoTicks: false`**, `PlatformWorkerEnabled: true` (if worker runs in prod) |
| `start-app.ps1` | Do **not** force demo ticks when `ASPNETCORE_ENVIRONMENT=Production` |

Optional new flag (if cleaner than env-only):

```json
"Chart": {
  "PlatformExcludeSyntheticSources": true
}
```

Default `false` in Development, **`true` in Production** — filters Timescale read and/or Redis rebuild.

### 2.2 Worker

`MarketDataWorker.RunDemoTicksAsync` — already no-ops when `PlatformWorkerDemoTicks=false`. **Verify** no other path writes `demo-worker` in Production.

`PlatformChartSeedRunner` / `--seed-platform-charts`:

- Log warning if `ASPNETCORE_ENVIRONMENT=Production`.
- Exit non-zero or require `--force-dev-seed` flag when Production (prevent accidental seed in prod DB).

### 2.3 Chart read path (critical)

`RedisTimescaleChartHistoryProvider` and/or `TimescaleCandleStore.ReadCandlesAsync`:

When `PlatformExcludeSyntheticSources` (or Production profile):

```sql
-- conceptual filter
WHERE source NOT IN ('seed', 'demo-worker')
```

Apply **before** building `ChartResponse`. If filter removes all rows, return null or empty with log — **do not** fall through to Legacy Dhan on Platform plane.

**Redis:** Cached entries that included synthetic bars must be invalidated after deploy (document flush command in runbook).

### 2.4 API disclosure field

Extend `ChartResponse` (backward-compatible optional fields):

```csharp
// Example
bool ChartDataSimulated = false;  // true if any included bar was seed/demo OR if synthetic present before filter in dev
string? ChartDataQuality = "Historical"; // Historical | Simulated | Mixed
```

Or expose header `X-Chart-Data-Quality: Historical | Simulated` from `BoardController.GetChart` when Platform plane.

**Development:** When synthetic bars are **included** in response, set `ChartDataQuality=Simulated` (or `Mixed`).

**Production:** Synthetic excluded from candles; quality **Historical** when mstock/dhan historical + worker sources only.

---

## Task 3 — UI transparency

### 3.1 Badge

When chart payload indicates simulated data (`ChartDataQuality` / `chartDataQuality === 'Simulated' | 'Mixed'`, or legacy: any exposure of synthetic flag):

- Show persistent badge: **`DEMO DATA`** (stakeholder-approved label; alt copy **SIMULATED MARKET DATA** in i18n only if product asks).

When **only** real sources (`mstock-historical`, `dhan-historical`, `mstock-worker`): **no badge**.

**Touchpoints (minimal):**

| File | Change |
|------|--------|
| `frontend/src/app/core/board.models.ts` | Optional fields on chart DTO |
| `frontend/src/app/app.component.html` | Badge near chart title |
| `frontend/src/app/app.component.scss` | Subtle warning style |
| `frontend/src/app/app.component.ts` | Bind flag from last chart load |
| `frontend/src/app/core/chart-ui.util.spec.ts` | One test for badge predicate helper if extracted |

### 3.2 Do not break Platform faithful sanitize

Keep `platformFaithful` session behavior; badge is orthogonal to bar filtering.

---

## Task 4 — Documentation & handoff

1. `docs/phase1a.1/BACKFILL-RUNBOOK.md` — credentials, command, SQL verify:

```sql
SELECT source, COUNT(*) FROM candles
WHERE symbol='NIFTY' AND interval='5minute'
GROUP BY source ORDER BY 2 DESC;
```

2. Update `docs/day3/PLATFORM-DATA-PLANE.md` — short §Historical backfill + source column values.
3. **Do not** mark `PHASE-EXECUTION-LOG` PASS — Agent C only.
4. Log Agent B block in execution log (READY FOR AGENT C).

---

## Verification (Agent B self-check before handoff)

```powershell
.\scripts\platform-infra.ps1
# Backfill NIFTY 5m (see BACKFILL-RUNBOOK)
$env:Chart__PlatformWorkerDemoTicks='false'
.\start-app.ps1   # or run API with Production appsettings overlay for gate test

Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full'
```

- [ ] `chartSource` = Platform
- [ ] Last session bars match broker-ish OHLC (not flat 25000 demo anchor)
- [ ] Timescale: `mstock-historical` and/or `dhan-historical` counts **> 0** for NIFTY 5m
- [ ] With demo ticks **off**, weekend run: **no new** `demo-worker` rows after 10+ minutes
- [ ] Dev profile + demo on: **DEMO DATA** badge visible
- [ ] `dotnet test` — new backfill tests green

---

## Success criteria (Agent C gate)

Single question:

```text
On Saturday (market closed), does NIFTY 5m show the last real market session — not synthetic candles?
```

Expected: **YES** with `PlatformWorkerDemoTicks=false` and backfill complete.

**Then:** 1A.1 PASS → resume Phase 1A MIDCPNIFTY Agent C (no new MIDCPNIFTY code until then).

---

## Rollback

| Level | Action |
|-------|--------|
| Config | `Chart:DataPlane=Legacy` |
| Backfill | Timescale rows harmless; optional delete `WHERE source IN ('mstock-historical','dhan-historical')` per symbol |
| UI badge | Hide via feature flag or revert frontend-only commit |