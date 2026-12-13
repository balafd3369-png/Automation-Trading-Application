# Day 1 — tomorrow runbook (execution only)

**Mode:** measuring + certainty — **not** infrastructure.  
**SLO lens:** `docs/PRODUCTION-SLO.md`  
**Exit:** `docs/DAY-1-COMPLETE-CHECKLIST.md`

---

## Step 1 — Restart API

```powershell
cd Automation-Trading-Application\backend
dotnet build
dotnet run
```

Verify: `http://127.0.0.1:45211/metrics` → **200 OK** (values may be zero).

Do not polish metrics.

---

## Step 2 — Phase 0.5 k6

From `Automation-Trading-Application/`:

```bash
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=NIFTY -e VUS=10 tests/perf/chart-load.js
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=BANKNIFTY -e VUS=10 tests/perf/chart-load.js
k6 run -e BASE_URL=http://127.0.0.1:45211 -e SYMBOL=FINNIFTY -e VUS=10 tests/perf/chart-load.js
```

Capture: **p50, p95, p99, avg, error rate** → `docs/PERFORMANCE-BASELINE-PHASE0.5.md`

---

## Step 3 — Manual cold / warm

| Symbol | Cold (s) | Warm (s) |
|--------|----------|----------|
| NIFTY | | |
| BANKNIFTY | | |
| FINNIFTY | | |

Procedure: `PERFORMANCE-BASELINE-PHASE0.5.md`

---

## Step 4 — Audit review

Walk `docs/CHART-DATA-FLOW-AUDIT.md` — every path tagged:

- **Trading**
- **Display-Legacy**
- **Must-Move-To-Worker**

Unclassified = Day 1 not done.

---

## Step 5 — Golden test (recommended)

`tests/golden/nifty-partial-candle.json` → `IntradayTickBuilder.BuildBars` → expected OHLC unit test.

**Before:** Redis, Timescale, MarketDataWorker.

---

## Forbidden tomorrow

❌ Redis · ❌ Timescale · ❌ MarketDataWorker · ❌ SignalR redesign · ❌ Fyers · ❌ m.Stock optimization

---

## Day 1 complete when

- `/metrics` responds  
- Baseline doc filled + **committed**  
- NIFTY / BANKNIFTY / FINNIFTY cold + warm + p50/p95/p99  
- Chart dependency map reviewed  
- InstrumentCatalog schema accepted  
- Golden fixture strategy accepted  

---

## Decision filter (sprint)

> Will this improve chart-open latency, candle correctness, or platform scalability per `PRODUCTION-SLO.md`?

If **no** → not in this sprint.