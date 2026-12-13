# Day 1 complete — definition of done

**Day 1 is NOT “8 hours worked”.** Day 1 removes uncertainty; **no** Redis, Timescale, worker, or SignalR implementation.

---

## Checklist

| # | Item | Evidence |
|---|------|----------|
| 1 | **Phase 0.5 baseline complete** | `docs/PERFORMANCE-BASELINE-PHASE0.5.md` — k6 p50/p95/p99/avg/errors + cold/warm × NIFTY, BANKNIFTY, FINNIFTY |
| 2 | **Baseline committed** | Git commit with filled tables (or PR) |
| 3 | **Chart dependency map complete** | `docs/CHART-DATA-FLOW-AUDIT.md` + `docs/audit/DAY1-AUDIT-INVENTORY.md` |
| 4 | **`/metrics` alive** | `GET http://127.0.0.1:45211/metrics` → 200, Prometheus text (zeros OK) |
| 5 | **InstrumentCatalog schema agreed** | `docs/INSTRUMENT-CATALOG-SCHEMA.md` |
| 6 | **No unresolved chart provider decisions** | Dhan = trading only for v1 display migration; m.Stock = worker feed; options = Legacy |
| 7 | **Candle fixture strategy documented** | `tests/golden/README.md` + `docs/audit/GOLDEN-VALIDATION-PLAN.md` |
| 8 | **Day 1 audit pack** | `docs/audit/METRICS-CATALOG.md`, `SLO-DEFINITION.md` |
| 9 | **Chart correlation logging** | `ChartRequestAudit.cs`, `BoardController.GetChart`, FE `X-Correlation-Id` |

**Agent C sign-off:** **PASS** 2025-11-22 — see `PHASE-EXECUTION-LOG.md`.

---

## Explicitly out of scope for Day 1

- ❌ Redis implementation  
- ❌ Timescale implementation  
- ❌ MarketDataWorker implementation  
- ❌ SignalR changes  

---

## Gate to Day 2

**All boxes checked** → start `IChartHistoryProvider` implementation (Day 2).

**SLO lens:** Progress measured against `docs/PRODUCTION-SLO.md`, not hours.

---

## Release gate (end of sprint)

Only revisit architecture after:

```
Phase 0.5 ✅ → Day 1 ✅ → Day 2 ✅ → Day 3 ✅ → Day 4 ✅ → Phase 0.6 ✅ → SLO validation ✅
```