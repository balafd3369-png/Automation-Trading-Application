# Architecture Agent — Latency assessment

**Task:** LATENCY-ASSESS-2026-12-01  
**Mode:** READ-ONLY  
**Authority:** Final technical assessment (end of `LATENCY-ASSESSMENT.md`)

## Approved pipeline (reference)

`m.Stock WebSocket → Type-A parser → worker → PlatformCandlePipeline → Timescale + Redis → ChartHub (CandleUpdated) → browser`

## VERIFIED current shape

| Segment | Implementation | Notes |
|---------|----------------|-------|
| m.Stock WebSocket | `MarketDataWorker.cs` | Same auth client as legacy; inline read loop |
| Binary parser | `MStockTypeATickParser.cs` | Invoked from worker ingest |
| Channels (bounded, ordered) | **Absent** | No `System.Threading.Channels` on hot path |
| Candle builder | `IntradayTickBuilder` + `PlatformCandlePipeline` | In-process, sync under `lock (_gate)` |
| Redis | `RedisChartSeriesCache` / warmer | Per-interval refresh after upsert |
| Timescale | `TimescaleCandleStore` | Sequential upserts per row |
| SignalR (platform) | `ChartHub` `/hubs/chart`, `CandleUpdated` | Group per symbol+interval |
| SignalR (UI today) | `MarketChartHub` `/hubs/market-chart`, `chartLive` | `ChartStreamService` |
| Angular live | `ChartLiveCoordinator` → `chart-stream.service.ts` | **Not subscribed to ChartHub** |

## BOTTLENECK / RISK (architecture)

| ID | Class | Finding |
|----|-------|---------|
| A-01 | **RISK** | Approved doc mentions Channels + ordered processing; code uses **single global lock** on pipeline — cross-symbol head-of-line blocking at scale |
| A-02 | **BOTTLENECK** | Timescale N+1 upsert per tick batch (known P2 backlog) |
| A-03 | **RISK** | **Dual SignalR planes** — platform ticks broadcast on `ChartHub`; UI listens on `MarketChartHub` (1D.2 mismatch). **E2E worker→browser latency is undefined for platform path** |
| A-04 | **RISK** | `ChartPlatformMetrics` histogram buckets for `chart_load_ms` are **static zeros**; `RecordChartLoad` never called |
| A-05 | **RISK** | No tick-level correlation / trace id from WS frame → SignalR payload |
| A-06 | **RISK** | Stage 3 / 100-symbol load not validated; equity cap staged at 10 |

## Can we achieve &lt;1s receive-to-browser @ 100 users?

**Verdict: NOT PROVEN — likely NOT for platform live path until 1D.2 alignment + instrumentation + load evidence.**

- **HTTP chart read path** (Redis/Timescale): measurable via k6 (`tests/perf/chart-load-scenarios.js`, threshold p95&lt;1000ms) — **must be executed**; no current archived E2E numbers in repo for 100 VU.
- **Live tick → candle → push → render**: **NOT MEASURED**; UI path may not receive platform `CandleUpdated` at all.

## Smallest changes toward target (no rewrite)

1. **P3-UI-001/002** — Angular subscribe to `/hubs/chart`, `Subscribe`/`CandleUpdated` (frozen until Stage 2 PASS per gates; still the minimal functional fix).
2. **Instrumentation only** — `tickId`, `wsReceivedUtc`, per-hop `Stopwatch` spans exported as Prometheus histograms (new metrics, no pipeline redesign).
3. **Per-symbol lock** in `PlatformCandlePipeline` (P2-PERF-003) — reduces cross-symbol blocking.
4. **Defer Channels** until histograms prove queueing need.

## final_signoff

Architecture-agent: This assessment is **documentation-only**. Sub-second @ 100 users is **not claimed**. Next: execute `LATENCY-BENCHMARK-PLAN.md` before optimization.