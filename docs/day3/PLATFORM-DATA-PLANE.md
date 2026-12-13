# Day 3 — Platform data plane

**Branch:** `feature/market-data-platform`  
**Default:** `Chart:DataPlane` = **`Legacy`** (Day 2 behavior).

---

## Architecture

```text
GET /api/board/chart/{name}
  → BoardController.GetChart
    → IChartHistoryProvider (ChartDataPlaneChartHistoryProvider)
        ├─ Legacy (default)
        │    └─ LegacyCompositeChartHistoryProvider → MockMarketService → Dhan
        └─ Platform
             └─ RedisTimescaleChartHistoryProvider
                  ├─ Redis key chart:{SYMBOL}:{interval}:{fast|mid|full}
                  └─ Timescale candles table (on miss)
```

**Platform rule:** No Dhan chart REST on the Platform read path.

---

## Configuration

| Key | Example | Purpose |
|-----|---------|---------|
| `Chart:DataPlane` | `Legacy` \| `Platform` | Provider selection |
| `Chart:RedisConnection` | `127.0.0.1:6379` | Read-through cache |
| `Chart:TimescaleConnection` | `Host=127.0.0.1;Port=5433;...` | Historical bars |
| `Chart:RedisChartTtlSeconds` | `60` | Cache TTL |

**Rollback (config only):**

```powershell
$env:Chart__DataPlane = "Legacy"
# restart API
```

Or set in `appsettings.json` and restart — no code change.

---

## Local infra

```powershell
.\scripts\platform-infra.ps1 -Action up
.\scripts\seed-platform-charts.ps1
```

Docker: `docker-compose.platform.yml` (Redis **6379**, Timescale **5433**).

Seed command:

```powershell
cd backend
$env:Chart__TimescaleConnection = "Host=127.0.0.1;Port=5433;Database=charts;Username=platform;Password=platform"
dotnet run --no-launch-profile -- --seed-platform-charts
```

Deterministic seed: **NIFTY / BANKNIFTY / FINNIFTY** × **minute / 5minute / 15minute** (24 bars each) — see `PlatformChartSeedDefaults`.

---

## Redis flow

1. Build key `chart:NIFTY:5minute:full` (depth: `fast` \| `mid` \| `full`).
2. **Hit** → log `PlatformChart RedisHit` → return cached `ChartResponse`.
3. **Miss** → log `PlatformChart RedisMiss` → Timescale read → populate Redis → return.

---

## Timescale flow

Table `candles` PK `(symbol, interval, bar_time)`; upsert via `ICandleStore.UpsertCandles`.

Read: `PlatformChart TimescaleRead` log with bar count.

---

## Response headers

| Header | Values |
|--------|--------|
| `X-Chart-Source` | `legacy` \| `redis` \| `timescale` |
| `X-Chart-Data-Age` | seconds since last bar |

---

## Verification commands

```powershell
.\stop-app.ps1
cd backend
dotnet build
dotnet run
curl.exe -s -o NUL -w "%{http_code}" http://127.0.0.1:45211/metrics
```

**Legacy (default):**

```powershell
curl.exe -s "http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full"
```

**Platform** (after seed, set `Chart:DataPlane` to `Platform`, flush Redis between miss/hit tests):

```powershell
curl.exe -s -D - "http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full&nocache=1" -o NUL | Select-String X-Chart
```

Expect first request `X-Chart-Source: timescale`, second `redis` (same URL after cache warm).

---

## Out of scope (Day 4)

Worker, SignalR, preload, live ingestion, background polling.

---

## Metrics

`/metrics` exposes `redis_hit_rate`, `redis_chart_hits_total`, `redis_chart_misses_total` (in-process counters).

**Agent C:** full steps in `docs/day3/AGENT-C-CHECKLIST.md`.