# Chart data flow audit — Day 1 deliverable

**Purpose:** Single migration checklist — every path from **HTTP/UI** to **broker chart APIs**.  
**Target (Day 4):** Desktop → API → Redis/Timescale — **not** Desktop → Broker.  
**Status:** Audit snapshot — fill “Migration tag” as Day 1 progresses.

---

## Executive summary

| Layer | Today | Target |
|-------|--------|--------|
| **Desktop** | `board.service.ts` → `GET /api/board/chart/{name}` only | Same (correct) |
| **API controller** | `BoardController.GetChart` → `MockMarketService.ChartAsync` | → `IChartHistoryProvider` + `Chart:DataPlane` |
| **Chart history** | `LoadBrokerIntradayCandlesAsync` → **Dhan REST** (primary) + **IBrokerMarketClient** (m.Stock) + disk cache | **Platform** worker → Redis/Timescale only |
| **Live ticks** | Dhan/m.Stock WS **inside API process** | **MarketDataWorker** + m.Stock `IMarketDataFeed` |
| **Options charts** | `OptionChartAsync` → broker | **Legacy** until F&O `InstrumentCatalog` |

**Open provider decision (locked):** Index display migrates off **Dhan chart REST**; Dhan stays **trading**. No new experiments.

---

## Primary user chart path (indices)

```
Angular app.component.ts loadChart()
  → board.service.ts chart(name, interval, depth)
    → GET /api/board/chart/{name}?interval=&depth=
      → BoardController.GetChart (OutputCache 40s)
        → MockMarketService.ChartAsync
          → ChartAsyncCore
            → LoadBrokerIntradayCandlesAsync   ← broker fan-out
            → SanitizeBars / cache / ChartResponse
```

| Step | File | Method | Migration tag |
|------|------|--------|----------------|
| UI | `frontend/.../app.component.ts` | `loadChart`, `scheduleChartLoad` | **OK** — API only |
| HTTP client | `frontend/.../board.service.ts` | `chart()` | **OK** |
| API | `Controllers/BoardController.cs` | `GetChart` | **Refactor** → `IChartHistoryProvider` |
| Orchestration | `Services/MockMarketService.cs` | `ChartAsync` / `ChartAsyncCore` | **Legacy** behind provider |
| Loader | `Services/MockMarketService.cs` | `LoadBrokerIntradayCandlesAsync` | **Must-Move-To-Worker** (broker calls) |

---

## `LoadBrokerIntradayCandlesAsync` — broker touchpoints

**Entry:** `MockMarketService.cs` ~3417

### Branch A — Dhan display charts (current default when `CanLoadCharts`)

| Condition | Broker call | API |
|-----------|-------------|-----|
| Index intraday | `DhanReferenceFeed.GetBoardCandlesAsync` | Dhan POST `charts/intraday` |
| Equity intraday | `GetBoardCandlesAsync` (today + history) | Same |
| Rate limit 805 | `TrySeedIndexChartFromLocalCache` | **Disk** `IndexChartDiskCache` / `DhanIntradayDiskCache` — not broker, not target truth |
| After Dhan empty + `dhanOnly` | Local cache seed | Disk |

**Methods (Dhan):** `DhanReferenceFeed.cs` — `GetBoardCandlesAsync`, `GetIntradayCandlesAsync`, `SendChartAsync`

**Tag:** **Display-Legacy** → remove from read path when `Chart:DataPlane=Platform`

### Branch B — `dhanOnly` short-circuit

When Dhan fails and `PreferDhanForDisplay` + active: returns empty or disk only (~3656–3677).

**Tag:** **Display-Legacy**

### Branch C — m.Stock / `IBrokerMarketClient` (when not dhan-only)

| Depth | Broker call | Client impl |
|-------|-------------|-------------|
| Fast | `Broker.GetIntradayCandlesAsync` | `DhanBrokerMarketClient` → Dhan **or** `MStockAuthClient` |
| Fast | `Broker.GetCandlesAsync` (range) | Same |
| Mid/Full | Loops + `Broker.GetIntradayCandlesAsync` / chunked history | Same |

**File:** `Broker/MStockAuthClient.cs` — `GetIntradayCandlesAsync` → m.Stock OpenAPI intraday  
**File:** `Broker/DhanBrokerMarketClient.cs` — delegates to `DhanReferenceFeed` when Dhan replaces m.Stock

**Tag:** **Must-Move-To-Worker** (single m.Stock identity)

### Branch D — Supplement / resample (still Dhan)

| Method | Broker |
|--------|--------|
| `SupplementDhanIntradayFromMinuteAsync` | `GetBoardCandlesAsync` minute |
| `ResolveTodayBarsAsync` (related) | Dhan minute boards |

**Tag:** **Must-Move-To-Worker**

---

## In-memory chart cache (API process)

| Mechanism | File | Notes |
|-----------|------|-------|
| `_chartResponseCache` | `MockMarketService.cs` | Per-instance; ~3 min TTL Full |
| `_chartResponseCache` (slices) | `DhanReferenceFeed.cs` | Per Dhan HTTP slice |
| ASP.NET output cache | `ChartOutputCachePolicy` + `GetChart` | 40s vary by name/interval/depth |
| Browser | `chart-persistence.service.ts` | `localStorage` — not source of truth |

**Tag:** Replace hot path with **Redis**; durable with **Timescale**

---

## Secondary HTTP chart entry points

| Consumer | File | Method | Reaches broker? |
|----------|------|--------|-----------------|
| Option chart | `BoardController.cs` | `GetOptionChart` → `OptionChartAsync` | **Yes** — `Broker.GetIntradayCandlesAsync` |
| Chart debug | `ChartDebugController.cs` | debug pipeline | **Yes** — Dhan + `LoadBrokerIntradayCandlesAsync` |
| Broker auth probe | `BrokerAuthController.cs` | dhan-chart-probe / compare | **Yes** — intentional ops |
| Paper agent | `PaperAgentController.cs` | `ChartAsync` 15m | **Yes** |
| Integration test | `BoardApiTests.cs` | `GetChart` | **Yes** (test env) |

**Migration:**

- **Options** → stay **Legacy** per §5.5 P0-7 until F&O catalog  
- **Debug/probe** → keep broker for parity ops OR read-only Platform compare  
- **Strategies** → indirect `ChartAsync` (below)

---

## Background / strategy chart reads (same broker stack)

| File | Calls |
|------|--------|
| `TenAmIntradayStrategy.cs` | `ChartAsync` |
| `StrategyRecommendationEngine.cs` | `ChartAsync` |
| `StockB1RejectionStrategy.cs` | `ChartAsync` (sync) |
| `MockMarketService.cs` | `ChartAsync` warm / zone paths ~3261, 1868, etc. |

**Tag:** **Display-Legacy** — later use Platform provider or internal Redis reader

---

## Live data (ticks → bars) — not history HTTP, but chart correctness

```
DhanMarketDataWebSocketService / MStockMarketDataWebSocketService (Program.cs hosted)
  → MockMarketService.IngestDhanWebSocketTicksAsync / IngestWebSocketTicksAsync
    → board LTP + optional IntradayTickBuilder.BuildBars
      → ChartLiveStreamService (SignalR)
```

| Component | File | Target |
|-----------|------|--------|
| WS ingest | `DhanMarketDataWebSocketService.cs`, `MStockMarketDataWebSocketService.cs` | **MarketDataWorker** |
| Tick → bar | `IntradayTickBuilder.cs` | Worker + **golden tests** (`tests/golden/`) |
| SignalR | `ChartLiveStreamService.cs`, `chart-stream.service.ts` | API subscribes Redis pub/sub |

**Risk (P0):** Wrong `IntradayTickBuilder` / interval close → wrong Redis/Timescale. **Golden fixtures before Redis writes.**

---

## Frontend — no direct broker

| Call | Destination |
|------|-------------|
| `board.chart()` | `/api/board/chart/...` only |
| Option chart | `/api/board/option-chart` |
| SignalR | `/hubs/market-chart` |

✅ Rule #1 satisfied on client.

---

## Config flags affecting chart plane (Day 1 must document)

| Key | Effect |
|-----|--------|
| `Dhan.PreferDhanForDisplay` | `dhanOnly` in loader |
| `Dhan.UseForIndexCharts` / `UseForEquityCharts` | `CanLoadCharts` |
| `Dhan.ReplaceMStockBroker` | `IBrokerMarketClient` = Dhan vs m.Stock |
| `Chart.DataPlane` | **`Legacy`** (default) \| **`Platform`** (Day 3+) — **not wired yet** |

**Locked decision:** Platform phase turns off **Dhan chart REST** for subscriber display; trading flags unchanged.

---

## Migration checklist (copy to Day 1 ticket)

- [ ] `BoardController.GetChart` uses only `IChartHistoryProvider` (Day 2)
- [ ] `Chart:DataPlane` routes Legacy vs Platform (Day 3)
- [ ] Zero broker calls on Platform read path for NIFTY/BANKNIFTY/FINNIFTY/MIDCPNIFTY (Day 4)
- [ ] `LoadBrokerIntradayCandlesAsync` not invoked from Platform provider
- [ ] WS moved to `MarketDataWorker` (Day 4)
- [ ] Options remain Legacy until catalog
- [ ] Disk cache `IndexChartDiskCache` / bundled seed not used as Platform truth
- [ ] Headers `X-Chart-Source`, `X-Chart-Data-Age` on chart responses (Day 3)

---

## Instrument catalog

Schema agreed: `docs/INSTRUMENT-CATALOG-SCHEMA.md`  
Code boundary: `backend/Services/MarketData/IInstrumentCatalog.cs`

---

## Related docs

- `PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`
- `PERFORMANCE-BASELINE-PHASE0.5.md`
- `PRODUCTION-SLO.md`
- `DAY-1-COMPLETE-CHECKLIST.md`