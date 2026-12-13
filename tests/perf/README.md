# Chart load performance (k6)

Used for **Phase 0.5** (single-environment baseline) and **Phase 0.6** (10 / 50 / 100 / 250 / 500 VUs).

## Prerequisites

- [k6](https://grafana.com/docs/k6/latest/set-up/install-k6/) installed
- Backend running (`HOW-TO-RUN.md`, default port **45211**)
- Phase 0.6: Platform data plane — `.\scripts\platform-infra.ps1`, worker on, Redis warm
- If auth is required, set `AUTH_TOKEN` (Bearer JWT)

## Commands

```bash
# Phase 0.5 — single symbol, 10 VUs
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=NIFTY -e VUS=10 tests/perf/chart-load.js

# Phase 1A — MIDCPNIFTY smoke
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=MIDCPNIFTY -e VUS=10 tests/perf/chart-load.js

# Phase 0.6 — multi-symbol rotation
k6 run -e BASE_URL=http://127.0.0.1:45211 -e VUS=100 -e DURATION=60s tests/perf/chart-load-scenarios.js
```

```powershell
# Full VU ladder + warm-up (Windows)
.\scripts\run-phase06-k6.ps1
```

## SignalR fan-out (Phase 0.6)

```powershell
cd tests\perf
npm install @microsoft/signalr --no-save
node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Clients 10 -Symbol NIFTY -DurationSec 60
```

## Output

- Console: p50, p95, p99 for custom metric `chart_load_ms`
- File: `tests/perf/last-chart-load-summary.txt`
- Phase 0.6 matrix: `docs/phase0.6/k6/*.txt`

Record results in `docs/PERFORMANCE-BASELINE-PHASE0.5.md` **Phase 0.6** section.

## Success (Phase 0.6, warm)

| Gate | Target |
|------|--------|
| **p95** | **&lt; 1000 ms** @ **100 VUs** |
| **p99** | **&lt; 2000 ms** |
| **http_req_failed** | **&lt; 1%** |
| **redis_hit_rate** | **&gt; 90%** |

See `docs/phases/DAY-0.6-AGENT-B-BRIEF.md` and `docs/PRODUCTION-SLO.md`.