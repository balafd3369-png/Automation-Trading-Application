# Latency benchmark plan

**Goal:** Measure **p50, p95, p99** for chart latency at **1, 10, 50, 100** concurrent users; separate server vs network where possible; trace drops/stale/queue buildup.

**Prerequisite:** Backend + Docker (Redis/Timescale) running; Stage 2 ingest healthy (`market_ticks_total` &gt; 0 when testing live path).

---

## Phase A — HTTP chart read (existing tooling)

**What it tests:** `GET /api/board/chart/{symbol}` — Redis/Timescale read path (poll/refresh UX), **not** WebSocket→SignalR live.

| Step | VUs | Script | Duration | Symbols | Intervals |
|------|-----|--------|----------|---------|-----------|
| A1 | 1 | `perf-baseline.ps1` | 20 iters | NIFTY | 5minute |
| A2 | 10,50,100 | `run-phase06-k6.ps1` | 60s each | NIFTY,BANKNIFTY,FINNIFTY | 5minute |
| A3 | 100 | k6 + `SYMBOLS=RELIANCE,TCS,INFY` | 60s | Stage-2 equity set | 1m,5m,15m |

**Commands:**

```powershell
cd Automation-Trading-Application
.\scripts\perf-baseline.ps1 -BaseUrl http://127.0.0.1:45211 -Symbol NIFTY -Iterations 50
.\scripts\run-phase06-k6.ps1 -VuSteps 1,10,50,100 -Duration 60s
```

**Archive:** copy outputs to `docs/performance/evidence/http-chart-YYYYMMDD/`.

**Acceptance (initial hypothesis — must be validated by run):**

| Metric | Suggested gate (HTTP only) |
|--------|----------------------------|
| p50 | &lt; 200ms warm Redis |
| p95 | &lt; 1000ms (matches k6 threshold) |
| p99 | &lt; 2000ms (matches k6 threshold) |

**Auth:** If APIs require JWT, pass `-e AUTH_TOKEN=...` to k6 (do not commit token).

---

## Phase B — Prometheus snapshot (during load)

While k6 runs, scrape every 10s:

```powershell
Invoke-RestMethod http://127.0.0.1:45211/metrics | Out-File docs/performance/evidence/metrics-T0.txt
```

Record: `redis_hit_rate`, `worker_candle_build_ms_sum/count`, `market_feed_freshness_seconds`, `ws_reconnects_total`, `signalr_connections`.

**p50/p95/p99:** **not available** from current metrics for candle build — only mean = sum/count.

---

## Phase C — Live path (requires instrumentation + 1D.2)

**NOT MEASURABLE with current code alone.**

| Step | Requirement |
|------|-------------|
| C1 | P3: UI connects to `/hubs/chart`, `Subscribe`, `CandleUpdated` |
| C2 | Add `tickId`, `wsReceivedUtc`, `publishedUtc` to payload (implementation backlog LAT-INS-001) |
| C3 | Browser log receipt `clientReceivedUtc` + `performance.mark` |
| C4 | Compute E2E = receipt − wsReceivedUtc; aggregate percentiles offline |

**Load:** 1 / 10 / 50 / 100 SignalR connections (custom k6 `websockets` or Playwright) — **to be added** after C1–C2.

---

## Phase D — Concurrency matrix (orchestrator checklist)

| # | Users | Path | Symbols | Evidence file |
|---|-------|------|---------|---------------|
| D1 | 1 | HTTP chart | 1 index | required |
| D2 | 10 | HTTP chart | 3 indices | required |
| D3 | 50 | HTTP chart | 3 indices | required |
| D4 | 100 | HTTP chart | 3 indices | required |
| D5 | 100 | HTTP chart | 10 equities (Stage 2 cap) | after P1-VAL-001 |
| D6 | 1–100 | SignalR E2E | 1 symbol | after Phase C |

---

## Negative tests

| Check | How |
|-------|-----|
| Message drops | `market_ticks_total` delta vs WS log `ticksAccepted` |
| Duplicates | Same `tickId` twice on client (after LAT-INS-001) |
| Stale data | `market_feed_freshness_seconds` &gt; 5; UI `streaming=false` |
| Queue buildup | N/A until Channels exist; watch CPU + `_gate` contention |
| Connection churn | `ws_reconnects_total` delta during test |
| Global lock | CPU profiling under multi-symbol ticks (dotnet trace) |

---

## Reporting template

Save `docs/performance/evidence/LATENCY-RUN-YYYYMMDD.md`:

```markdown
## Environment
- Date, market open?, demo vs live ticks
- VUs, symbols, intervals

## HTTP chart (k6)
| VUs | p50 | p95 | p99 | fail% |

## Metrics snapshot
- redis_hit_rate, worker build mean, freshness, ws_reconnects

## Verdict
PASS/FAIL vs &lt;1s p95 (HTTP) / NOT MEASURED (E2E)
```

**Testing-agent** signs; **validation-agent** reviews evidence files.