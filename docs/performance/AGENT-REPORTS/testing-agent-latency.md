# Testing Agent — Metrics & load-test review

**Task:** LATENCY-ASSESS-2026-12-01  
**Tests run this session:** None (no fabricated numbers)

## Available tests

| Asset | Measures | Concurrent users | p50/p95/p99 |
|-------|----------|------------------|-------------|
| `tests/perf/chart-load-scenarios.js` | HTTP `GET /api/board/chart/{symbol}` | `VUS` env: 10,50,100,250,500 via `run-phase06-k6.ps1` | k6 trend + thresholds `p(95)<1000`, `p(99)<2000` |
| `scripts/perf-baseline.ps1` | Same API, sequential | 1 effective | Computes p50/p95/p99 locally |
| `AppsettingsSecretsHygieneTests` | Security | — | N/A |
| Unit tests | Parser, pipeline, merger | 1 | No latency assertions |

## How to measure p50 / p95 / p99 accurately

### Server-side HTTP chart path (VERIFIED method)

```powershell
cd Automation-Trading-Application
# Requires k6: winget install GrafanaLabs.k6
.\scripts\run-phase06-k6.ps1 -BaseUrl http://127.0.0.1:45211 -VuSteps 1,10,50,100 -Duration 60s
```

- Output: `docs/phase0.6/k6/vus-{N}-*.txt` with `chart_load_ms` JSON percentiles
- **Includes:** network + API + Redis/Timescale read — **not** WebSocket ingest
- **Auth:** set `AUTH_TOKEN` in k6 env if `RequireAuthentication` blocks anonymous

### Prometheus scrape (LIMITED)

- `GET /metrics` — use `worker_candle_build_ms_sum/count` for **mean** build time only (not percentiles)
- `market_feed_freshness_seconds` — staleness, not latency
- **Do not** use `chart_load_ms_bucket` — buckets not populated (implementation-agent finding)

### End-to-end receive-to-browser (NOT MEASURED today)

Recommended (benchmark plan):

1. Instrument `tickId` + `wsReceivedUtc` in worker (future, approved scope).
2. Browser Performance API mark on `CandleUpdated` receipt (after P3 hub fix).
3. Optional Playwright/k6 browser or custom SignalR load generator — **not in repo**

## Regression / negative scenarios to run during benchmark

- `ws_reconnects_total` rate during load
- `market_ticks_total` stall with `market_feed_freshness_seconds` &gt; 5
- SignalR connection count vs VU
- Redis miss rate under cache pressure

## Verdict

**PASS** on review completeness. **BLOCKED** on claiming sub-second E2E until k6 matrix + (post-1D.2) SignalR E2E harness executed and archived.