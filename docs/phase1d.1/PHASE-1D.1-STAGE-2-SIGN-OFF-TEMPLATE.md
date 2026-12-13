# Phase 1D.1 — Stage 2 sign-off (10 symbols)

**Use during NSE cash session only:** 09:15–15:30 IST  
**Prerequisite:** [Stage 1 PASS](./evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md)  
**Checklist:** [STAGE-2-EVIDENCE-CHECKLIST.md](./STAGE-2-EVIDENCE-CHECKLIST.md)  
**Not required for PASS:** browser chart moving without refresh (**1D.2**)

### Pipeline under test

```text
m.Stock WS → PlatformCandlePipeline → Timescale → Redis → ChartHub.CandleUpdated
```

### Hard gates (all required for Stage 2 PASS)

| Gate | PASS |
|------|------|
| **SQL 1A** | **30 rows** (10 symbols × minute/5m/15m); buckets advance T0 → T1 |
| **SQL 1B** | 30 tails; `source` = `mstock-worker`; `close` moves in session |
| **API** | `chartSource=Platform`; latest candle **today** for all **10** |
| **Redis** | `chart:{SYM}:5minute:full` for all **10**; payload changes T0 → T1 |
| **SignalR** | `CandleUpdated` **> 0** for all **10** (5m interval acceptable) |
| **Metrics** | `market_ticks_total` / `worker_candle_builds_total` rise T0→T1; freshness low; no regressions |

**Do not block on:** UI refresh, `MaxSymbols=65`, 1D.2 ChartHub → Angular.

---

## Session record

| Field | Value |
|-------|-------|
| Date (IST) | |
| Market window | 09:15–15:30 |
| Validator (Agent C) | |
| Git commit / branch | |
| `PlatformEquityLiveMaxSymbols` | **10** |
| m.Stock session | CONNECTED / disconnected |
| Backend restart before enable | yes / no |
| Evidence bundle path | `docs/phase1d.1/evidence/session-____-stage2-gates.md` |

**Enable:**

```powershell
.\stop-app.ps1
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '10'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\scripts\start-backend-tee-session.ps1
```

**Worker log (paste):** `MarketDataWorker subscribe: tokenCount=... equitiesMissingToken=...`

**Metrics T1 (paste):** `market_ticks_total=...` `worker_candle_builds_total=...` `market_feed_freshness_seconds=...`

---

## Pilot symbols (code)

| # | Symbol | Token registered (Y/N) |
|---|--------|------------------------|
| 1 | RELIANCE | |
| 2 | TCS | |
| 3 | INFY | |
| 4 | HDFCBANK | |
| 5 | ICICIBANK | |
| 6 | SBIN | |
| 7 | ITC | |
| 8 | LT | |
| 9 | BHARTIARTL | |
| 10 | KOTAKBANK | |

---

## 1. SQL — today’s candles (10 × 3 intervals)

```powershell
$pg = 'automation-trading-application-timescaledb-1'
$syms = "'RELIANCE','TCS','INFY','HDFCBANK','ICICIBANK','SBIN','ITC','LT','BHARTIARTL','KOTAKBANK'"
docker exec $pg psql -U platform -d charts -c @"
SELECT symbol, interval, MAX(bar_time) AS latest_bucket, COUNT(*) AS bars_today
FROM candles
WHERE symbol IN ($syms)
  AND bar_time::date = CURRENT_DATE
GROUP BY symbol, interval
ORDER BY symbol, interval;
"@
```

### 1A summary

| Metric | T0 | T1 | PASS |
|--------|----|----|------|
| Row count | | | **30** each snapshot |
| Buckets advance | | | At least one row per symbol moves T0→T1 |

### 1B tail source

```powershell
docker exec $pg psql -U platform -d charts -c @"
SELECT DISTINCT ON (symbol, interval)
       symbol, interval, bar_time, close, source
FROM candles
WHERE symbol IN ($syms)
  AND bar_time::date = CURRENT_DATE
ORDER BY symbol, interval, bar_time DESC;
"@
```

| Check | PASS |
|-------|------|
| Row count | **30** |
| All `source` | `mstock-worker` |
| `close` moves (minute/5m) | At least on liquid names T0→T1 |

---

## 2. API — Platform tail (5minute fast)

**T0 / T1:** paste from `.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0|T1`

| sym | T0 chartSource | T0 tail today? | T1 close changed? | PASS |
|-----|----------------|----------------|-------------------|------|
| RELIANCE | | | | |
| TCS | | | | |
| INFY | | | | |
| HDFCBANK | | | | |
| ICICIBANK | | | | |
| SBIN | | | | |
| ITC | | | | |
| LT | | | | |
| BHARTIARTL | | | | |
| KOTAKBANK | | | | |

---

## 3. Redis — `chart:{SYM}:5minute:full`

| Key | T0 payloadSha16 | T1 payloadSha16 | Changed? | PASS |
|-----|-----------------|-----------------|----------|------|
| RELIANCE | | | | |
| TCS | | | | |
| INFY | | | | |
| HDFCBANK | | | | |
| ICICIBANK | | | | |
| SBIN | | | | |
| ITC | | | | |
| LT | | | | |
| BHARTIARTL | | | | |
| KOTAKBANK | | | | |

---

## 4. SignalR — `CandleUpdated` (5minute, 45s, 1 client)

| Symbol | messages | PASS |
|--------|----------|------|
| RELIANCE | | |
| TCS | | |
| INFY | | |
| HDFCBANK | | |
| ICICIBANK | | |
| SBIN | | |
| ITC | | |
| LT | | |
| BHARTIARTL | | |
| KOTAKBANK | | |

---

## 5. Non-goals (Stage 2)

| Item | In scope? |
|------|-----------|
| Angular chart without refresh | **No** → 1D.2 |
| `PlatformEquityLiveMaxSymbols=65` | **No** → Stage 3 |
| Architecture / parser changes | **No** — measurement only |

---

## 6. Verdict

**Stage 2 (max symbols = 10)** — all **six** gates must be **PASS**:

- [ ] SQL **1A** — 30 rows today; buckets advance T0 → T1  
- [ ] SQL **1B** — worker `source`; tail `close` moves  
- [ ] API — Platform + today for all 10  
- [ ] Redis — all 10 keys; payload changes T0 → T1  
- [ ] SignalR — `CandleUpdated` for all 10  
- [ ] **Metrics** — ticks/builds up; freshness low; stable `ws_reconnects`  

**Optional (does not block PASS):** SQL **1D** — today’s rows survive backend restart (same session).

**Result:** ☐ **PASS** &nbsp; ☐ **FAIL**

**Failures / gaps:**

```
(paste)
```

**Next (only if PASS):** Stage 3 (`MaxSymbols=65`) on a **new** session — do not start 1D.2 until rollout plan says so.

---

## 7. Log entry (on PASS — copy to `PHASE-EXECUTION-LOG.md`)

```markdown
### Phase 1D.1 — Stage 2 PASS (10 symbols)
- **Date (IST):** YYYY-MM-DD
- **Stage:** PlatformEquityLiveMaxSymbols=10 (Phase1b pilot)
- **Evidence:** docs/phase1d.1/evidence/session-YYYY-MM-DD-stage2-gates.md
- **SQL:** 30× today rows; mstock-worker tails; T0→T1 advance
- **SignalR:** CandleUpdated on all 10 pilots
- **Metrics:** healthy T0→T1 (no regressions)
- **Next:** Stage 3 (max=65) — new session
```

**Signed:** _________________________ **Date:** __________