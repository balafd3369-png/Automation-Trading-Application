# Implementation Agent — READ-ONLY instrumentation audit

**Task:** LATENCY-ASSESS-2026-12-01  
**Code changes:** None

## Existing instrumentation (VERIFIED)

| Location | What exists | p50/p95/p99? |
|----------|-------------|--------------|
| `PlatformCandlePipeline.cs` | `Stopwatch` around tick→upsert→broadcast; `ChartPlatformMetrics.RecordCandleBuild(ms, count)` | **NO** — aggregate sum/count only |
| `ChartPlatformMetrics.cs` | Counters: `market_ticks_total`, `worker_candle_builds_total`, `ws_reconnects_total`; gauge `market_feed_freshness_seconds`, `signalr_connections`, `redis_hit_rate` | Histogram **labels** for `chart_load_ms` but buckets **hardcoded 0** |
| `ChartPlatformMetrics.RecordChartLoad` | Defined | **Never invoked** in codebase (grep) |
| `Program.cs` `/metrics` | Exports `ChartPlatformMetrics.ExportPrometheusText` | Partial |
| `SignalRServerHealthTracker` | Connection + `RecordHubBroadcast()` count | No latency |
| `MarketDataWorker` | Ingest stats: binaryMsg, ticksParsed (logs) | No histogram |
| `app.component.ts` | `performance.mark/measure` for **HTTP chart load** (`twb-chart-fast-load`, etc.) | Browser DevTools only; not aggregated |
| `chart-stream.service.ts` | `STREAM_STALE_MS = 8000` — streaming flag | Not latency |
| `tests/perf/chart-load-scenarios.js` | k6 `Trend('chart_load_ms')` | **HTTP GET only**; p95/p99 when run |
| `scripts/perf-baseline.ps1` | p50/p95/p99 on **chart API** | Manual; not stored in repo |

## Missing measurements (NOT MEASURED)

| Span | Status |
|------|--------|
| WebSocket arrival → parser complete | NOT MEASURED |
| Parser → queue delay | N/A (no queue) |
| Queue waiting time | N/A |
| Candle processing (parse/build) | Partial wall time in `RecordCandleBuild` (all intervals batched) |
| Redis write duration | NOT MEASURED |
| SignalR publish duration | NOT MEASURED |
| Browser message receipt | NOT MEASURED (no server timestamp in payload) |
| Browser chart render completion | Partial marks; no E2E correlation |
| End-to-end receive-to-browser | **NOT MEASURED** |

## Correlation / tracing

| Mechanism | Market data path |
|-----------|------------------|
| `X-Correlation-Id` | k6 HTTP chart requests only |
| Tick trace id in `CandleUpdated` payload | **Absent** |
| Order / risk `correlationId` | Trading path only |

## Timestamp sync (RISK)

- IST session buckets in `ChartSessionMerger` / `NseCashSession`
- SignalR payload uses `barTime.ToString("O")` (`PlatformCandlePipeline.BroadcastCandleAsync`)
- Browser uses `Date.now()` for stream staleness — **no shared tick clock**

## Files inspected (no edits)

`MarketDataWorker.cs`, `MStockTypeATickParser.cs`, `PlatformCandlePipeline.cs`, `TimescaleCandleStore.cs`, `RedisChartSeriesCache.cs`, `ChartHub.cs`, `MarketChartHub.cs`, `ChartLiveStreamService.cs`, `ChartPlatformMetrics.cs`, `chart-stream.service.ts`, `chart-live.coordinator.ts`