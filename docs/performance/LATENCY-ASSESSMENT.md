# Market-data latency assessment — Trade With Beast

**Date:** 2026-12-01  
**Orchestrator task:** LATENCY-ASSESS-2026-12-01  
**Mode:** READ-ONLY (no production code changes)  
**Objective:** Can the architecture achieve **&lt;1 second receive-to-browser** at **100 concurrent users**?

## Executive answer

| Question | Answer |
|----------|--------|
| Is sub-1s **proven** today? | **No** — **NOT MEASURED** for end-to-end live path |
| Is sub-1s **plausible** for HTTP chart reads? | **Testable** via existing k6 scripts; no archived 100-VU evidence in repo |
| Is sub-1s **plausible** for WS→browser live updates? | **Blocked by measurement gap + ChartHub vs UI hub mismatch** |
| Stage 3 / 100-symbol scale | **Not started** (gated on Stage 2) |

**Validation-agent verdict:** **FAIL** on proof of target (insufficient evidence), not a measured latency breach.

---

## Agent reports

| Agent | Report |
|-------|--------|
| Architecture | [AGENT-REPORTS/architecture-agent-latency.md](./AGENT-REPORTS/architecture-agent-latency.md) |
| Implementation (audit) | [AGENT-REPORTS/implementation-agent-latency.md](./AGENT-REPORTS/implementation-agent-latency.md) |
| Testing | [AGENT-REPORTS/testing-agent-latency.md](./AGENT-REPORTS/testing-agent-latency.md) |
| Validation | [AGENT-REPORTS/validation-agent-latency.md](./AGENT-REPORTS/validation-agent-latency.md) |

---

## Pipeline inspection summary

```text
m.Stock WebSocket (MarketDataWorker)
    → MStockTypeATickParser (binary)
    → PlatformCandlePipeline.ProcessTickAsync
           lock (_gate) { IntradayTickBuilder }
           → TimescaleCandleStore.UpsertCandlesAsync (per row)
           → Redis refresh
           → ChartHub.CandleUpdated  (/hubs/chart)

Angular ChartLiveCoordinator
    → ChartStreamService → MarketChartHub  (/hubs/market-chart, chartLive)
         (MockMarketService / legacy path — not ChartHub)
```

**VERIFIED:** Platform worker publishes to **`ChartHub`**.  
**VERIFIED:** UI subscribes to **`MarketChartHub`**.  
**RISK:** Receive-to-browser for **platform worker ticks** is not the path the chart UI uses today.

**VERIFIED:** No `System.Threading.Channels` on the market-data hot path (approved future shape not implemented).

---

## Hop-by-hop classification

| Hop | Class | Notes |
|-----|-------|-------|
| WS arrival → parser done | **NOT MEASURED** | Worker ingest counters in logs only |
| Parser → queue | **N/A** | No bounded channel queue |
| Queue wait | **N/A** | |
| Candle build (CPU) | **RISK** | Global `_gate`; `worker_candle_build_ms` = mean from sum/count |
| Timescale write | **BOTTLENECK** | Sequential upserts (P2-PERF-001) |
| Redis write | **NOT MEASURED** | No span metrics |
| SignalR publish | **NOT MEASURED** | `RecordHubBroadcast` count only |
| Network → browser | **NOT MEASURED** | |
| Browser render | **RISK** | `performance.measure` for HTTP loads only |
| **E2E WS → rendered bar** | **NOT MEASURED** | |

---

## Prometheus /metrics (VERIFIED)

| Metric | Useful for latency? |
|--------|---------------------|
| `market_ticks_total` | Throughput |
| `worker_candle_builds_total` | Throughput |
| `worker_candle_build_ms_sum/count` | **Mean** build time only |
| `market_feed_freshness_seconds` | Staleness (**&lt;5s** Stage 2 gate) |
| `ws_reconnects_total` | Connection churn **RISK** |
| `redis_hit_rate` | Read path, not live push |
| `chart_load_ms_*` | **BOTTLENECK** — buckets not populated; `RecordChartLoad` unused |
| `signalr_connections` | Concurrency |

**No p50/p95/p99** from `/metrics` for live pipeline today.

---

## Load & concurrency (NOT MEASURED this assessment)

| Users | Tool | What it measures |
|-------|------|------------------|
| 1 | `perf-baseline.ps1` | HTTP chart API |
| 10–500 | `run-phase06-k6.ps1` + `chart-load-scenarios.js` | HTTP chart API |
| 1–100 | SignalR + live tick E2E | **No harness in repo** |

**Duplicates / drops / stale:** No automated detection; infer from `market_feed_freshness_seconds`, WS idle logs, `STREAM_STALE_MS` (8s) in Angular.

---

## Timestamp & correlation (RISK)

- Bar times: IST-aware builders; SignalR ISO-8601 on bar bucket.
- No **`tickId`** / sequence from WS frame through hub payload.
- k6 **`X-Correlation-Id`** applies to HTTP chart tests only.

---

## Network vs server time

| Path | Server-only | Includes network |
|------|-------------|------------------|
| `Stopwatch` in `PlatformCandlePipeline` | Yes (build+DB+broadcast batch) | No |
| k6 `chart_load_ms` | No | Yes (client → API) |
| Browser `performance.measure` | No | Yes (HTTP fetch) |

Distinguishing server vs RTT requires timestamps on server payload + client receipt (not implemented).

---

## Architecture Agent — final technical assessment

1. **Do not claim** sub-1s @ 100 users until benchmarks in [LATENCY-BENCHMARK-PLAN.md](./LATENCY-BENCHMARK-PLAN.md) are executed and archived.
2. **Functional prerequisite:** Align Angular with `ChartHub` (P3 / 1D.2) before E2E platform latency sign-off.
3. **Smallest perf wins** without rewrite: fix metrics, per-symbol locks, optional hop timers — see [LATENCY-OPTIMIZATION-BACKLOG.md](./LATENCY-OPTIMIZATION-BACKLOG.md).
4. **Channels / ordered processing:** defer until measured queueing justifies (approved architecture, not implemented).
5. **Stage 2 PASS** remains prerequisite for scaling equity count and Angular push work.

**Architecture approval:** Assessment accepted as baseline; **performance target unproven**.

---

## Phase A update (measured 2026-12-01)

Executed localhost HTTP baseline — full tables in [evidence/LATENCY-RUN-20251201.md](./evidence/LATENCY-RUN-20251201.md).

- **NIFTY-only** `perf-baseline` (50 samples): p50 **36 ms**, p95 **53 ms** — **PASS** vs 1s HTTP gate.
- **k6** NIFTY/BANKNIFTY/FINNIFTY @ 1/10/50/100 VU: p95 ≈ **35 s** — **FAIL** vs 1s; **0%** HTTP errors.
- **Live WS → browser:** still **NOT MEASURED**.

## Restrictions honored

- No production code changes  
- No Stage 3  
- No live trading  
- No fabricated benchmark numbers  