# Phase 1D.1 Stage 2 — sign-off evidence bundle

**Copy to:** `session-YYYY-MM-DD-stage2-gates.md` after session  
**Baseline:** `feature/market-data-platform` @ __________ (commit at session)  
**Date (IST):** __________ **Validator:** __________  
**Config:** `PlatformEquityLiveMaxSymbols=10` · m.Stock **CONNECTED** ☐

**Pilots:** RELIANCE · TCS · INFY · HDFCBANK · ICICIBANK · SBIN · ITC · LT · BHARTIARTL · KOTAKBANK

**Raw captures:** `stage2-T0-*.txt` · `stage2-T1-*.txt` · worker tee log path: __________

---

## Six-gate validation summary

| Gate | Criterion (short) | Result | Notes |
|------|-------------------|--------|-------|
| **SQL 1A** | 30 rows; T0→T1 advance | ☐ PASS ☐ FAIL | |
| **SQL 1B** | 30 rows; `mstock-worker` | ☐ PASS ☐ FAIL | |
| **API** | Platform + today × 10 | ☐ PASS ☐ FAIL | |
| **Redis** | payloadSha16 changed × 10 | ☐ PASS ☐ FAIL | |
| **SignalR** | messages > 0 × 10 | ☐ PASS ☐ FAIL | |
| **Metrics** | rising; freshness low | ☐ PASS ☐ FAIL | |

**Stage 2 verdict:** ☐ **PASS** ☐ **FAIL** (failed gate: __________)

---

## Metrics

| Metric | T0 | T1 | PASS? |
|--------|----|----|-------|
| `market_ticks_total` | | | ☐ T1 > T0 |
| `worker_candle_builds_total` | | | ☐ T1 > T0 |
| `market_feed_freshness_seconds` | | | ☐ low at T1 |
| `ws_reconnects_total` | | | ☐ stable |

---

## SQL 1A / 1B (paste or attach)

```
(paste T0 SQL 1A + 1B sections)
```

```
(paste T1 SQL 1A + 1B sections)
```

---

## API (5minute fast)

```
(paste T0 API table)
```

```
(paste T1 API table)
```

---

## Redis `payloadSha16`

| Symbol | T0 | T1 | Changed? |
|--------|----|----|----------|
| RELIANCE | | | ☐ |
| TCS | | | ☐ |
| INFY | | | ☐ |
| HDFCBANK | | | ☐ |
| ICICIBANK | | | ☐ |
| SBIN | | | ☐ |
| ITC | | | ☐ |
| LT | | | ☐ |
| BHARTIARTL | | | ☐ |
| KOTAKBANK | | | ☐ |

---

## SignalR (`signalr-fanout.mjs`, 45s, 5m)

| Symbol | messages | PASS? |
|--------|----------|-------|
| RELIANCE | | ☐ >0 |
| TCS | | ☐ >0 |
| INFY | | ☐ >0 |
| HDFCBANK | | ☐ >0 |
| ICICIBANK | | ☐ >0 |
| SBIN | | ☐ >0 |
| ITC | | ☐ >0 |
| LT | | ☐ >0 |
| BHARTIARTL | | ☐ >0 |
| KOTAKBANK | | ☐ >0 |

---

## Worker (optional one-liner)

```
(paste MarketDataWorker subscribe: tokenCount=... equitiesMissingToken=...)
```

---

## Linked sign-off

- [ ] [`PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md`](../PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md) completed  
- [ ] [`PHASE-EXECUTION-LOG.md`](../../PHASE-EXECUTION-LOG.md) updated on PASS  

**Signed:** _________________________ **Date:** __________