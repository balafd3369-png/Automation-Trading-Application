# Agent A — Phase 0.6 Handoff (Load & SLO)

**Branch:** `feature/market-data-platform`  
**Prerequisite:** Day 4 = **PASS** (`docs/PHASE-EXECUTION-LOG.md`)  
**Phase goal:** Prove the Platform stack **scales before symbol expansion** — chart API, Redis, Timescale, SignalR fan-out.

**తెలుగు:** కొత్త సింబల్స్ కాదు — ముందు లోడ్ + SLO నిరూపించండి.

---

## Objective

Validate production SLOs (`docs/PRODUCTION-SLO.md`) on the **warm** Platform path:

```text
Chart:DataPlane=Platform
MarketDataWorker + Redis preload + Timescale
GET /api/board/chart/{symbol}  (NIFTY | BANKNIFTY | FINNIFTY)
ChartHub /hubs/chart (fan-out)
```

**No new symbols** (MIDCPNIFTY, Nifty 50) until Phase 0.6 **PASS**.

---

## Deliverables

| # | Artifact | Owner |
|---|----------|-------|
| 1 | **`docs/phases/DAY-0.6-AGENT-B-BRIEF.md`** | Agent A (scope for Builder) |
| 2 | **`docs/day0.6/AGENT-C-CHECKLIST.md`** | Agent A |
| 3 | k6 harness (`tests/perf/chart-load-scenarios.js`, `run-phase06-k6.ps1`) | Agent B |
| 4 | Evidence scripts (`scripts/collect-phase06-evidence.ps1`, Redis/Timescale snapshots) | Agent B |
| 5 | **`docs/PERFORMANCE-BASELINE-PHASE0.5.md`** § Phase 0.6 table filled | Agent C |
| 6 | **`docs/phase0.6/phase06-evidence.json`** (optional auto output) | Agent C |

---

## Scope — In

1. **Chart API SLO** — cold vs warm latency; p50/p95/p99 @ 10/50/100/250/500 VUs  
2. **Redis validation** — `INFO memory`, `INFO stats`, hit ratio from `/metrics`  
3. **SignalR fan-out** — 1 / 10 / 50 / 100 concurrent hub clients  
4. **Timescale throughput** — row count growth, simple query latency  
5. **Documentation only** for symbol expansion order (MIDCPNIFTY → Nifty 50) — **no code**

---

## Scope — Out

| Item | Reason |
|------|--------|
| MIDCPNIFTY / equity preload | After 0.6 PASS |
| Architecture / cache key changes | Frozen |
| New broker chart reads on Platform | Zero tolerance |
| Production deploy changes | Measurement on local/staging only |

---

## SLO gates (must meet for PASS)

| Metric | Target | Notes |
|--------|--------|--------|
| Warm chart request **p95** | **< 1 s** | k6 `chart_load_ms`; **100 VUs** minimum gate |
| Warm chart request **p99** | **< 2 s** | Same run |
| Redis hit ratio | **> 90%** | `redis_hit_rate` on `/metrics` during load |
| Chart API error rate | **< 1%** | k6 `http_req_failed` |
| SignalR abnormal disconnect rate | **< 0.5%** | Fan-out script + `signalr_connections` |

**Stretch (document, not blocking):** API-only p95 **< 100 ms** per `PRODUCTION-SLO.md` at moderate VUs with OutputCache warmed.

---

## Handoff to Agent B

Execute **`docs/phases/DAY-0.6-AGENT-B-BRIEF.md`** in order:

1. Confirm infra + Platform flags (Day 4 checklist subset)  
2. Add/ wire k6 scenario script + `run-phase06-k6.ps1`  
3. Add `collect-phase06-evidence.ps1` + snapshot helpers  
4. Warm caches before each VU ladder run  
5. Hand off to Agent C — **do not** mark PASS

---

## Handoff to Agent C

Run **`docs/day0.6/AGENT-C-CHECKLIST.md`**, record numbers in baseline doc, append sign-off to `PHASE-EXECUTION-LOG.md`.

**PASS** → Analyst may scope **MIDCPNIFTY** (first symbol expansion).  
**FAIL** → Return to Agent B with exact bottleneck (Redis, API, worker, SignalR).

---

## Sign-off template

```text
PHASE: 0.6 LOAD & SLO

Build Status: PASS / FAIL

Evidence:
- k6 matrix (10/50/100/250/500 VUs × 3 symbols)
- Redis INFO + hit rate
- SignalR fan-out (N clients)
- Timescale row counts / query ms

SLO:
- warm p95 @ 100 VUs: ___ ms
- redis_hit_rate: ___
- error rate: ___

Decision: PASS -> Symbol expansion planning | FAIL -> Builder
```