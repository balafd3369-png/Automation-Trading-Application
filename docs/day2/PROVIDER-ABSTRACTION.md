# Day 2 — provider abstraction

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Day 1 PASS  
**Goal:** Route chart reads through `IChartHistoryProvider` with **unchanged** runtime behavior.

---

## Current path (after Day 2)

```
GET /api/board/chart/{name}
  → BoardController.GetChart
    → IChartHistoryProvider.GetChartAsync
      → LegacyCompositeChartHistoryProvider
        → MockMarketService.ChartAsync (unchanged)
          → ChartAsyncCore → LoadBrokerIntradayCandlesAsync → Dhan / broker
```

**Config:** `Chart:DataPlane` = **`Legacy`** (read only; no Platform routing in Day 2).

---

## Types

| Type | File |
|------|------|
| `IChartHistoryProvider` | `Services/MarketData/IChartHistoryProvider.cs` |
| `LegacyCompositeChartHistoryProvider` | `Services/MarketData/LegacyCompositeChartHistoryProvider.cs` |
| `ChartOptions` | `Configuration/ChartOptions.cs` |

---

## DI (`Program.cs`)

```csharp
builder.Services.Configure<ChartOptions>(builder.Configuration.GetSection("Chart"));
builder.Services.AddSingleton<IChartHistoryProvider, LegacyCompositeChartHistoryProvider>();
```

---

## Future migration (Day 3+)

```
BoardController
  → IChartHistoryProvider (factory or decorator by Chart:DataPlane)
      → Platform: RedisTimescaleChartHistoryProvider (Day 3)
      → Legacy: LegacyCompositeChartHistoryProvider (fallback)
```

Controller **never** references `MockMarketService.ChartAsync` or Dhan types directly.

---

## Out of scope Day 2

Redis, Timescale, worker, SignalR, caching, m.Stock platform feed, API JSON changes.

---

## Agent C checks

- Build / run
- `X-Correlation-Id` + `ChartHttpAudit`
- NIFTY / BANKNIFTY / FINNIFTY responses comparable to `docs/baseline/Golden-Candles/`
- `Chart:DataPlane` = `Legacy`