# Day 4 — Worker and SignalR

**Branch:** `feature/market-data-platform`  
**Status:** Agent B implementation (hosted worker in API process for Day 4; separate exe remains a later split).

---

## Architecture

```text
m.Stock WebSocket (MarketDataWorker)
  → PlatformCandlePipeline (1m / 5m / 15m)
  → TimescaleCandleStore (upsert)
  → RedisChartSeriesCache (chart:{SYMBOL}:{interval}:{fast|mid|full})
  → ChartHub (/hubs/chart) CandleUpdated
  → Clients

REST (Platform): BoardController → RedisTimescaleChartHistoryProvider → Redis → Timescale
```

**Symbols:** NIFTY, BANKNIFTY, FINNIFTY only.  
**Dhan:** orders / display paths unchanged — not Platform chart history.

---

## Entrypoint

| Component | Type | Location |
|-----------|------|----------|
| `MarketDataWorker` | `BackgroundService` | `backend/Services/MarketData/MarketDataWorker.cs` |
| `PlatformCandlePipeline` | Singleton | `backend/Services/MarketData/PlatformCandlePipeline.cs` |
| `ChartHub` | SignalR | `backend/Hubs/ChartHub.cs` → `/hubs/chart` |
| Legacy live hub | SignalR | `MarketChartHub` → `/hubs/market-chart` (unchanged) |

Co-run with API: `dotnet run` in `backend/` (same as Day 3 gate ritual).

---

## Configuration

```json
{
  "Chart": {
    "DataPlane": "Legacy",
    "RedisConnection": "localhost:6379",
    "TimescaleConnection": "Host=localhost;Port=5433;...",
    "RedisChartTtlSeconds": 60,
    "PlatformWorkerEnabled": true,
    "PlatformWorkerDemoTicks": false
  }
}
```

| Flag | Effect |
|------|--------|
| `PlatformWorkerEnabled` | Starts `MarketDataWorker` loop (m.Stock WS + pipeline). Default `false`. |
| `PlatformWorkerDemoTicks` | When cash session is closed **or** no m.Stock session, inject synthetic ticks every 5s (verification only). Live session + valid m.Stock session uses real WS only. |
| `DataPlane` | `Platform` enables Redis/Timescale **reads** on chart API. Worker can run independently; reads stay Legacy until flipped. |

**Rollback (unchanged):** `Chart__DataPlane=Legacy` + API restart.

**Env overrides:**

```powershell
$env:Chart__PlatformWorkerEnabled="true"
$env:Chart__DataPlane="Platform"
```

---

## Worker lifecycle

| Phase | Behavior |
|-------|----------|
| Start | If `PlatformWorkerEnabled`, ensure Timescale schema; warm Redis from Timescale when rows exist |
| Run | Dedicated m.Stock WS subscribed to index tokens `26000`, `26009`, `26037`; ticks → aggregate → upsert → Redis preload → `CandleUpdated` |
| Reconnect | Idle &gt; 45s or socket close → reconnect; `ws_reconnects_total++` |
| Demo | Optional synthetic bars when `PlatformWorkerDemoTicks` and outside live window |
| Stop | Hosted service stops with API; Timescale retains truth; Redis TTL expires per `RedisChartTtlSeconds` |

---

## m.Stock flow

- Uses existing `MStockAuthClient` session (same as board WS).
- **Second** WebSocket connection (platform indices only) — board `MStockMarketDataWebSocketService` unchanged.
- Tokens: NIFTY `26000`, BANKNIFTY `26009`, FINNIFTY `26037`, MIDCPNIFTY `26074` (Phase 1A) via `IndexUniverse`.

---

## Redis preload

Keys (Day 3 frozen):

```text
chart:NIFTY:5minute:full
chart:BANKNIFTY:minute:fast
…
```

After each bar cycle, worker reads trailing bars from Timescale and `SET` all three depths (`fast` / `mid` / `full`).

---

## SignalR

**Hub URL:** `wss://{host}/hubs/chart`

| Client call | Behavior |
|-------------|----------|
| `Subscribe("NIFTY", "5minute")` | Join group `platform-chart:NIFTY:5minute` |
| `Unsubscribe("NIFTY", "5minute")` | Leave group |

**Event:** `CandleUpdated`

```json
{
  "symbol": "NIFTY",
  "interval": "5minute",
  "open": 25810,
  "high": 25815,
  "low": 25808,
  "close": 25812.4,
  "time": "2026-11-22T10:15:00+05:30"
}
```

---

## Metrics (`GET /metrics`)

| Metric | Source |
|--------|--------|
| `market_ticks_total` | Worker ingest |
| `market_feed_freshness_seconds` | Seconds since last tick (-1 if never) |
| `worker_candle_builds_total` | Bar build cycles |
| `worker_candle_build_ms_*` | Build latency sum/count |
| `redis_preload_refresh_total` | Redis warm operations |
| `ws_reconnects_total` | Platform WS reconnects |
| `signalr_connections` | `SignalRServerHealthTracker` (MarketChartHub + ChartHub) |
| Day 3 | `redis_hit_rate`, `redis_chart_hits_total`, `redis_chart_misses_total` |

---

## Failure handling

| Failure | Expected behavior |
|---------|-------------------|
| WS down | Reconnect loop; freshness gauge rises |
| Timescale down | Upsert warnings in logs; **no** empty Redis overwrite on read miss |
| Redis down | Timescale writes continue; API falls back to Timescale on miss |
| `PlatformWorkerEnabled=false` | Worker idle; chart API unchanged |
| Market closed | No live ticks unless `PlatformWorkerDemoTicks=true` |

---

## Agent C quick checks

1. `platform-infra.ps1` — Redis 6379, Timescale 5433  
2. Enable worker + Platform plane; restart API  
3. `curl /metrics` — `market_ticks_total`, `redis_preload_refresh_total` &gt; 0  
4. `redis-cli KEYS 'chart:NIFTY:*'`  
5. SignalR test client on `/hubs/chart` → `Subscribe` → receive `CandleUpdated`  
6. Rollback `Chart__DataPlane=Legacy` → Legacy chart path

Full checklist: `docs/day4/AGENT-C-CHECKLIST.md`.

---

## Troubleshooting (demo stall)

If `market_ticks_total` stays at **1** and `worker_candle_builds_total` at **0**:

1. Check API logs for `MarketDataWorker chart config:` (Redis/Timescale **in-process** values, password redacted).
2. Check `Timescale upsert OpenAsync starting|completed|failed` — isolates block vs throw.
3. Confirm `Chart__TimescaleConnection` matches Day 3 (`Host=127.0.0.1;Port=5433;Database=charts;...`).
4. A single symbol failure no longer aborts the demo cycle (per-symbol catch); unhandled faults restart the parallel loop after 3s.

**Healthy demo (off-session):** within one ~5s cycle, expect `market_ticks_total >= 3` and `worker_candle_builds_total >= 3`.