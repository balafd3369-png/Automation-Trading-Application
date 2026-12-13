# Agent A — Day 3 Handoff (Platform Data Plane)

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Day 2 = **PASS** (`docs/PHASE-EXECUTION-LOG.md`)  
**Phase goal:** Add **Redis + TimescaleDB read path** behind `Chart:DataPlane`, with **default = Legacy** and **config-only rollback**.

**తెలుగు (లక్ష్యం):** Redis వేగం + Timescale నిజం — కానీ **`DataPlane=Legacy`** ఉంటే ఈ రోజు ముందున్న ప్రవర్తన **అలాగే** ఉండాలి; Worker/SignalR మాత్రం Day 4.

---

## Objective

When operators set `Chart:DataPlane` to **`Platform`** and infra is up, chart reads use **Redis → Timescale** (no Dhan REST on that read path).  
When **`Legacy`** (default), **zero** change from Day 2.

**Target routing (after Day 3):**

```text
BoardController.GetChart
  → IChartHistoryProvider (resolved by Chart:DataPlane)
      → Legacy  → LegacyCompositeChartHistoryProvider → MockMarketService / Dhan
      → Platform → RedisTimescaleChartHistoryProvider → Redis → Timescale
```

---

## Scope — In

| Item | Notes |
|------|--------|
| **Docker / scripts** | Local Redis + Timescale (or Postgres+timescale ext); connection strings in config |
| **Timescale schema** | Hypertable `candles` PK `(symbol, interval, time)` — §PHASE0 Day 3 |
| **Redis key layout** | e.g. `chart:{symbol}:{interval}:series:recent` — §PHASE0 §5.1-B |
| **`RedisTimescaleChartHistoryProvider`** | Platform reads only; no broker chart REST |
| **`Chart:DataPlane` wiring** | Factory/decorator registers correct provider per request scope |
| **Rollback** | `Chart__DataPlane=Legacy` + restart → same golden payloads as Day 2 |
| **Headers (Platform path)** | `X-Chart-Source`, `X-Chart-Data-Age` (P0-2) |
| **`ICandleStore.UpsertCandles`** | **Internal** idempotent writes (seed/migration/demo only; worker is Day 4) |
| **Metrics** | Wire `chart_load_ms`, `redis_hit_rate` (or stubs → real on chart read) |
| **`CONFIGURATION.md`** | Rollback procedure |
| **`docs/day3/PLATFORM-DATA-PLANE.md`** | Current vs Platform paths, migration, diagram |

**Manual seed allowed** on Day 3 so Agent C can test Platform without worker (SQL/seed tool calling `ICandleStore`).

---

## Scope — Out (Day 4+)

Do **not** ship in Day 3:

- `MarketDataWorker` / m.Stock WebSocket feed
- SignalR hub, push aggregation, frontend poll changes
- Index preload at worker startup
- Options chart Platform path (stay **Legacy** until instrument catalog — P0-7)
- Removing Dhan from **trading** paths
- Changing chart **JSON body** contract (headers + existing fields only)
- Client-side localStorage authority changes (operator doc only)

---

## Deliverables (Agent B)

1. **Infrastructure**
   - `docker-compose` (or `scripts/`) for Redis + Timescale
   - `appsettings.Development.json` / env samples for connection strings

2. **Storage**
   - Migration SQL for hypertable + indexes
   - `ICandleStore` + Timescale implementation
   - Redis read helpers (GET series / latest)

3. **Providers**
   - `RedisTimescaleChartHistoryProvider`
   - `IChartHistoryProvider` registration: **Legacy default**; Platform when configured **and** deps healthy (document fail-open → Legacy vs 503 — pick one in `PLATFORM-DATA-PLANE.md`, prefer **fallback to Legacy** if Platform deps down for local dev)

4. **Controller**
   - Keep `GetChart` on **`IChartHistoryProvider` only**
   - Apply response headers on chart responses (at least Platform; Legacy may echo `legacy` + age from last bar if cheap)

5. **Documentation**
   - `docs/day3/PLATFORM-DATA-PLANE.md` (diagram + rollback)
   - Update `CONFIGURATION.md` rollback steps if new keys added

6. **Tests**
   - Unit/integration: DataPlane=Legacy → golden-compatible path (no Redis required in CI default)
   - Optional: Platform tests behind `[Trait("Platform")]` or Testcontainers when available

---

## Configuration (locked)

```json
{
  "Chart": {
    "DataPlane": "Legacy"
  }
}
```

| Value | Behavior |
|-------|----------|
| `Legacy` | Day 2 path only |
| `Platform` | Redis → Timescale; **no** Dhan chart fetch on read |

**Env rollback:** `Chart__DataPlane=Legacy`

---

## Operational gate (Agent B/C)

```powershell
.\stop-app.ps1
cd backend
dotnet build
dotnet run
curl http://127.0.0.1:45211/metrics
```

Expected: **HTTP 200**

---

## Agent C — Verification Requirements

### Functional — Legacy (mandatory)

- `Chart:DataPlane=Legacy`
- NIFTY / BANKNIFTY / FINNIFTY 5m vs `docs/baseline/Golden-Candles/` — **unchanged**
- `ChartHttpAudit` + `X-Correlation-Id` still work

### Functional — Platform (when infra + seed present)

- `Chart:DataPlane=Platform`
- Warm `GET /api/board/chart/NIFTY?interval=5minute&depth=full` — data from Redis or Timescale
- Response includes `X-Chart-Source` / `X-Chart-Data-Age`
- **No** Dhan chart HTTP on Platform read (log/proxy audit)

### Rollback

- Switch to Legacy, restart — golden responses again
- Document time-to-rollback (target ~minutes, P0-1)

### Architecture

- Controller does not reference Redis, Npgsql, or Dhan in `GetChart`
- Worker project **not** required for Day 3 PASS

### PASS criteria (all)

- [ ] Build + run; `/metrics` 200
- [ ] **Legacy default** unchanged vs Day 2 golden
- [ ] Platform path proven with seed (at least one symbol/interval)
- [ ] Rollback documented and tested once
- [ ] docker-compose (or equivalent) committed
- [ ] No Worker / SignalR scope creep

### FAIL (immediate)

- Legacy golden drift with `DataPlane=Legacy`
- Platform read calls Dhan chart API
- Worker or SignalR merged as Day 3 “bonus”
- Cannot rollback via config only

---

## Handoff to Agent B

Implement **only** the deliverables above.  
Sign-off template: append to `docs/PHASE-EXECUTION-LOG.md` when Agent C completes.

```text
PHASE: DAY 3 PLATFORM DATA PLANE
Build Status: PASS / FAIL
Artifacts:
- RedisTimescaleChartHistoryProvider
- ICandleStore + schema/migration
- docker-compose / scripts
- docs/day3/PLATFORM-DATA-PLANE.md
Verification:
- Legacy golden unchanged
- Platform read + headers
- Rollback to Legacy
Decision: PASS -> Open Day 4 | FAIL -> Return to Builder
```

**Gate rule:** Day 4 (Worker + preload + SignalR) **cannot** start until Agent C signs Day 3 PASS.