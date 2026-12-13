# Day 1 — audit inventory

**Branch:** `feature/market-data-platform`  
**Phase:** Day 1 — audit & observability only (no infrastructure)  
**Related:** `docs/CHART-DATA-FLOW-AUDIT.md`

---

## Chart HTTP endpoints

| Endpoint | Controller | Service | Provider path today |
|----------|------------|---------|---------------------|
| `GET /api/board/chart/{name}` | `BoardController.GetChart` | `MockMarketService.ChartAsync` → `ChartAsyncCore` → `LoadBrokerIntradayCandlesAsync` | **Dhan** REST (`DhanReferenceFeed`) and/or **m.Stock** (`IBrokerMarketClient`) |
| `GET /api/board/option-chart` | `BoardController.GetOptionChart` | `MockMarketService.OptionChartAsync` | Broker intraday (**Legacy** — out of Platform Phase 1) |
| `GET /api/broker/*` (chart probes) | `BrokerAuthController` | Dhan compare / probe | Ops only |

---

## Primary data flow (index chart)

```
Client (board.service.chart)
  → GET /api/board/chart/{name}?interval=&depth=
    → BoardController.GetChart
      → [Day 1] ChartRequestAudit + X-Correlation-Id
      → MockMarketService.ChartAsync
        → ChartAsyncCore
          → LoadBrokerIntradayCandlesAsync
            → DhanReferenceFeed.GetBoardCandlesAsync  (display)
            → Broker.GetIntradayCandlesAsync          (fallback)
            → IndexChartDiskCache / DhanIntradayDiskCache (disk)
      → ChartResponse JSON
```

**Migration tags:** see `CHART-DATA-FLOW-AUDIT.md` — all broker hops → **Must-Move-To-Worker** for Platform.

---

## Dependencies (chart read path)

| Layer | Component | File |
|-------|-----------|------|
| API | Output cache 40s | `ChartOutputCachePolicy`, `GetChart` attribute |
| Service | In-memory chart cache | `MockMarketService._chartResponseCache` |
| Dhan | Slice cache + rate limit | `DhanReferenceFeed._chartResponseCache` |
| Disk | Index / intraday JSON | `IndexChartDiskCache`, `DhanIntradayDiskCache` |
| Browser | localStorage | `chart-persistence.service.ts` |
| Config | `Chart:DataPlane` | `appsettings.json` (**Legacy** default; routing Day 3) |
| Dhan flags | `PreferDhanForDisplay`, `UseFor*Charts` | `DhanOptions` |

---

## Providers (display plane today)

| Provider | Role | When active |
|----------|------|-------------|
| **Dhan** | Chart intraday REST | `CanLoadCharts`, `PreferDhanForDisplay` |
| **m.Stock** | Chart REST via `MStockAuthClient` | `dhanOnly` false + session |
| **Synthetic / disk** | Seed / stale cache | Rate limit, empty Dhan |
| **Dhan** | Trading only (target) | Orders — **not** Platform charts at scale |

---

## Failure points (observed Phase 0.5)

| Failure | Symptom | Evidence |
|---------|---------|----------|
| Dhan rate limit 805 | Empty `candles`, fast 200 | Phase 0.5 golden snapshots |
| Cold broker load | ~22s NIFTY pre-rebuild | `PERFORMANCE-BASELINE-PHASE0.5.md` |
| Per-user fan-out | API load scales with users | Architecture risk (Platform fix) |
| Output cache | Stale 40s response | `ChartOutputCachePolicy` |
| Poisoned localStorage | Wrong UI paint | `twb.chart.v2` |

---

## Missing metrics (Day 1 → Day 3)

See `METRICS-CATALOG.md`. Day 1 adds **structured logs** only; Prometheus counters wired later.

---

## Day 1 tracing (implemented)

| Field | Source |
|-------|--------|
| `RequestId` | `X-Correlation-Id` request header or `HttpContext.TraceIdentifier` |
| `Symbol` | route `{name}` |
| `Interval` | query `interval` |
| `Depth` | query `depth` |
| `Provider` | `ChartResponse.ChartSource` |
| `DurationMs` | `Stopwatch` in `GetChart` |
| `Bars` | `Candles.Count` |
| `StatusCode` | 200 / 404 |

**Code:** `Services/ChartRequestAudit.cs`, `BoardController.GetChart`  
**Log event:** `ChartHttpAudit` (structured template for log aggregators)

**Response header (echo):** `X-Correlation-Id` — trace support only; JSON body unchanged.