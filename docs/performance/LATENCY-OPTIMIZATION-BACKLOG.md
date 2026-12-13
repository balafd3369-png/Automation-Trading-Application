# Latency optimization backlog (minimal change)

Ordered by **smallest diff** toward measurable sub-1s — **no rewrite** of working ingest/read core.

| ID | Class | Change | Files (indicative) | Depends | Expected effect |
|----|-------|--------|--------------------|---------|-----------------|
| LAT-INS-001 | NOT MEASURED → fix | Wire `RecordChartLoad` on chart API; real Prometheus histogram (or `System.Diagnostics.Metrics`) | `ChartPlatformMetrics.cs`, chart controller/provider | — | p95 HTTP visible in `/metrics` |
| LAT-INS-002 | NOT MEASURED | Per-hop timers: `ws_parse_ms`, `candle_build_ms`, `timescale_upsert_ms`, `redis_ms`, `signalr_ms` | `MarketDataWorker`, `PlatformCandlePipeline`, stores | LAT-INS-001 | Server-side percentiles via scrape |
| LAT-INS-003 | RISK | `tickId` + UTC timestamps on `CandleUpdated` payload | `PlatformCandlePipeline`, `ChartHub` | P3 UI | E2E trace |
| LAT-P3-001 | VERIFIED gap | Angular: `/hubs/chart`, `Subscribe`, `CandleUpdated` | `chart-stream.service.ts` | **P1-VAL-002 PASS** | Enables live platform path |
| LAT-P2-001 | BOTTLENECK | Per-symbol lock in `PlatformCandlePipeline` | `PlatformCandlePipeline.cs` | P2-PERF-003 | Less cross-symbol blocking |
| LAT-P2-002 | BOTTLENECK | Bulk Timescale upsert | `TimescaleCandleStore.cs` | P2-PERF-001 | Lower write latency under load |
| LAT-P2-003 | RISK | Demote verbose upsert logs | `TimescaleCandleStore.cs` | — | Less I/O wait |
| LAT-TEST-001 | NOT MEASURED | Archive k6 1/10/50/100 matrix | `docs/performance/evidence/` | Runbook | Proof for HTTP path |
| LAT-TEST-002 | NOT MEASURED | SignalR load script (post P3) | `tests/perf/` | LAT-P3-001 | 100-user push test |
| LAT-ARCH-001 | RISK (future) | Bounded `Channel<T>` per symbol | worker + pipeline | Proof from LAT-INS-002 | Backpressure only if needed |

## Explicitly deferred

- Kafka, K8s, microservices split
- Replacing m.Stock / Dhan providers
- Stage 3 65-symbol cap until Stage 2 PASS

## Success criteria (revised)

| Scope | Target | Evidence |
|-------|--------|----------|
| HTTP chart @ 100 VU | p95 &lt; 1000ms | k6 archived |
| Live tick → browser | p95 &lt; 1000ms | Phase C + correlation |
| 100 concurrent SignalR | stable `signalr_connections`, no reconnect storm | metrics + logs |

Until LAT-TEST-001 and (later) LAT-TEST-002 complete: **do not mark latency objective achieved**.