# Validation Agent — Target evidence review

**Task:** LATENCY-ASSESS-2026-12-01  
**Target:** &lt;1s receive-to-browser @ 100 concurrent users

## Verdict: **FAIL** (evidence insufficient — not a performance failure of a measured system)

| Criterion | Result | Class |
|-----------|--------|-------|
| Sub-second E2E proven | **No** | NOT MEASURED |
| p50/p95/p99 for E2E | **No** | NOT MEASURED |
| p95 HTTP chart @ 100 VU archived | **No** in repo | NOT MEASURED |
| Platform path reaches browser | **No** | VERIFIED gap (hub mismatch) |
| Correlation id on ticks | **No** | NOT MEASURED |
| Load tests 1/10/50/100 executed & stored | **No** this sprint | NOT MEASURED |
| Stage 2 metrics (`market_ticks_total` &gt; 0, etc.) | Operator evidence | separate gate |

## Independent checks performed

- Read agent reports and source refs (no trust-only)
- Confirmed `chart-stream.service.ts` → `/hubs/market-chart` vs `PlatformCandlePipeline` → `ChartHub`
- Confirmed no fake benchmark numbers in deliverables

## NEEDS HUMAN / orchestrator next steps

1. Run benchmark plan during market hours with live or demo ticks.
2. Archive k6 outputs under `docs/performance/evidence/`.
3. Complete P1-VAL-001 before treating latency as production sign-off.
4. P3 UI alignment required before E2E platform latency sign-off.

## Classification summary

| Class | Count (key items) |
|-------|-------------------|
| VERIFIED | Dual hub topology; global pipeline lock; aggregate candle build metric |
| BOTTLENECK | Global `_gate`; Timescale per-row upsert; stub Prometheus histogram |
| RISK | No Channels; WS churn; no trace ids; 1D.2 blocks E2E |
| NOT MEASURED | All hop latencies; E2E; 100-user live path |