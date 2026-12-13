# Phase A HTTP chart latency run — 2026-12-01

**Task:** LATENCY-PHASE-A-2026-12-01  
**Target:** `GET /api/board/chart/{symbol}` — **HTTP read path only** (not WebSocket→SignalR→browser).  
**Host:** `http://127.0.0.1:45211` (local dev — **not production**).

## Environment

| Check | Result |
|-------|--------|
| Redis (`automation-trading-application-redis-1`) | Up ~13h |
| Timescale (`automation-trading-application-timescaledb-1`) | Up (healthy) |
| `/metrics` | 200 |
| `/health` | 404 (endpoint absent; not a blocker) |
| k6 | `C:\Program Files\k6\k6.exe` |
| Market session / worker ticks | **Off** — `market_feed_freshness_seconds=-1`, `market_ticks_total=0` |
| `redis_hit_rate` (pre/post) | **0** (Prometheus gauge) |

Warm-up before matrix: NIFTY ~175ms; BANKNIFTY ~35127ms; FINNIFTY ~35134ms.

## Threshold (HTTP only)

**Pass:** `chart_load_ms` p95 **&lt; 1000 ms** (k6 script threshold).

## A1 — Single-user sequential (`perf-baseline.ps1`, NIFTY only)

| Metric | Value |
|--------|------:|
| p50 | 36 ms |
| p95 | 53 ms |
| p99 | 35145 ms |
| avg | 740 ms |
| Samples | 50 |
| Error rate | 0% |

**Verdict (NIFTY, warm):** **PASS** p95 vs 1s (after first slow sample).

Raw: [http-chart-20251201/perf-baseline-nifty-50.txt](./http-chart-20251201/perf-baseline-nifty-50.txt)

## A2 — k6 constant-VU matrix (`chart-load-scenarios.js`)

Symbols: **NIFTY,BANKNIFTY,FINNIFTY** (rotation). Interval: 5minute. Duration: **60s** each. Sleep: 0.2s.

| VUs | Duration | med (p50) | p95 | max† | http_req_failed | Requests | Throughput (req/s) | k6 threshold |
|-----|----------|----------:|----:|-----:|----------------:|---------:|-------------------:|:------------:|
| 1 | 60s | 35125 ms | 35130.4 ms | 35131 ms | 0% | 3 | 0.042 | **FAIL** |
| 10 | 60s | 35070.5 ms | 35089.1 ms | 35091 ms | 0% | 20 | 0.284 | **FAIL** |
| 50 | 60s | 17540.5 ms | 35126 ms | 35127 ms | 0% | 200 | 2.817 | **FAIL** |
| 100 | 60s | 35140 ms | 35150 ms | 35151 ms | 0% | 300 | 4.231 | **FAIL** |

† Saved k6 `handleSummary` does **not** export `p(99)`; **max** is from archived summary JSON (not estimated).

**Verdict (default 3-symbol k6 scenario):** **FAIL** — p95 ≈ **35 s** at all VU steps.

Artifacts: [http-chart-20251201/k6/](./http-chart-20251201/k6/) (`vus-*-*.txt`, `k6-vus-*-console.log`).

Metrics: [metrics-pre.txt](./http-chart-20251201/metrics-pre.txt), [metrics-post.txt](./http-chart-20251201/metrics-post.txt).

## Live WebSocket → browser

**NOT MEASURED** in Phase A. See [LATENCY-ASSESSMENT.md](../LATENCY-ASSESSMENT.md).

## Interpretation (Architecture)

1. **NIFTY** after Redis warm: sub-50 ms p95 — meets HTTP gate in isolation.
2. **BANKNIFTY / FINNIFTY** ~35 s per request in this environment — dominates k6 percentiles (`redis_hit_rate=0`, large miss/cold path).
3. Load at 100 VU did not increase HTTP error rate; latency stayed bound by slow symbol path, not queue collapse.
4. Prometheus `chart_load_ms` histogram on server remained **empty** (`chart_load_ms_count=0`) — server-side chart timing still **NOT MEASURED** in `/metrics`.

## Overall Phase A verdict

| Scope | p95 vs 1s |
|-------|-----------|
| HTTP NIFTY warm (1 user, baseline) | **PASS** |
| HTTP 3-symbol k6 @ 1/10/50/100 VU | **FAIL** |
| Live tick → browser | **NOT MEASURED** |

**Signed by:** architecture-agent (final) — see `docs/agent-workflow/APPROVALS/LATENCY-PHASE-A-2026-12-01.md#final_signoff`.