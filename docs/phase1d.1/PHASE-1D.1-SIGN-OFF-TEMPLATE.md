# Phase 1D.1 — Agent C sign-off template (equity live Platform pipeline)

**Use during NSE cash session only:** 09:15–15:30 IST  
**Canaries:** RELIANCE, TCS, INFY (`PlatformEquityLiveMaxSymbols=3`)  
**Prerequisite:** Phase **1C.1** PASS (historical Platform for canaries)  
**Not required for 1D.1 PASS:** browser chart moving without refresh (**1D.2**)

Copy this file per session or fill inline. Attach screenshots / log snippets where noted.

### What 1D.1 proves (not the browser)

```text
m.Stock WS → PlatformCandlePipeline → Timescale → Redis → ChartHub.CandleUpdated
```

Session evidence only — no further design work until gates below pass or fail.

### Hard gates (all required for Stage PASS)

| Gate | PASS |
|------|------|
| **SQL 1A** | 9 rows (RELIANCE/TCS/INFY × minute/5m/15m); buckets advance T0 → T1 |
| **SQL 1B** | Tail `source` = worker (`mstock-worker`); `close` moves in session |
| **Redis** | `chart:{SYM}:5minute:full` for all three canaries changes while market open |
| **API** | `chartSource=Platform`; latest candle is **today** |
| **SignalR** | `CandleUpdated` for all three canaries |

If all five pass: **1D.1 = PASS** even when the chart still needs refresh (**1D.2 = OPEN**).

**Do not block on:** chart moves without refresh, Angular `ChartHub` subscription, UI merge.

### Rollout decision tree

```text
Stage 1: MaxSymbols=3  (RELIANCE, TCS, INFY) → PASS? → Stage 2
Stage 2: MaxSymbols=10 (pilot list)            → PASS? → Stage 3
Stage 3: MaxSymbols=65 (full board)            → PASS? → start Phase 1D.2
```

Each stage = **new session** + fresh sign-off copy. **Do not** jump to 65 on first live day.

---

## Session record

| Field | Value |
|-------|-------|
| Date (IST) | |
| Market window | 09:15–15:30 |
| Validator (Agent C) | |
| Git commit / branch | |
| `PlatformEquityLiveMaxSymbols` | **3** (stage 1 — do not use 65 on first live session) |
| m.Stock session | CONNECTED / disconnected (circle one) |
| Backend restart before enable | yes / no |

**Enable (before `start-app.ps1`):**

```powershell
.\stop-app.ps1
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '3'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\start-app.ps1
```

**Worker log (paste one line):** `MarketDataWorker subscribe: tokenCount=... equitiesMissingToken=...`

---

## 1. SQL — today’s candles (all intervals)

**Container** (adjust name if different):

```powershell
$pg = 'automation-trading-application-timescaledb-1'
$u = 'platform'
$db = 'charts'
```

### 1A. Snapshot — latest bucket per symbol × interval

Run at **session start (T0)**, again **~5 minutes later (T1)**, and optionally **~15 minutes (T2)**.

```sql
SELECT symbol,
       interval,
       MAX(bar_time) AS latest_bucket,
       COUNT(*) AS bars_today
FROM candles
WHERE symbol IN ('RELIANCE', 'TCS', 'INFY')
  AND bar_time::date = CURRENT_DATE
GROUP BY symbol, interval
ORDER BY symbol, interval;
```

**PASS (each snapshot):** **9 rows** — every canary has `minute`, `5minute`, `15minute` with `latest_bucket` on **today** (IST date in DB).

| symbol | interval | T0 latest_bucket | T1 latest_bucket | T2 latest_bucket | PASS |
|--------|----------|------------------|------------------|------------------|------|
| RELIANCE | minute | | | | |
| RELIANCE | 5minute | | | | |
| RELIANCE | 15minute | | | | |
| TCS | minute | | | | |
| TCS | 5minute | | | | |
| TCS | 15minute | | | | |
| INFY | minute | | | | |
| INFY | 5minute | | | | |
| INFY | 15minute | | | | |

**PASS (T0 → T1):** `latest_bucket` and/or `bars_today` **increases** for at least one row per symbol while market is open.

One-liner from PowerShell:

```powershell
docker exec $pg psql -U $u -d $db -c @"
SELECT symbol, interval, MAX(bar_time) AS latest_bucket, COUNT(*) AS bars_today
FROM candles
WHERE symbol IN ('RELIANCE', 'TCS', 'INFY')
  AND bar_time::date = CURRENT_DATE
GROUP BY symbol, interval
ORDER BY symbol, interval;
"@
```

### 1B. Tail bar — close + source (per interval)

Confirms the **forming / latest** bar is from the platform worker, not stale backfill only.

```sql
SELECT DISTINCT ON (symbol, interval)
       symbol,
       interval,
       bar_time,
       open,
       high,
       low,
       close,
       source
FROM candles
WHERE symbol IN ('RELIANCE', 'TCS', 'INFY')
  AND bar_time::date = CURRENT_DATE
ORDER BY symbol, interval, bar_time DESC;
```

**PASS:** 9 rows; `source` is **`mstock-worker`** (or project’s `PlatformCandleSources.MStockWorker` value) during live session; re-run at T1 — **`close`** changes on **minute** and **5minute** for liquid names.

```powershell
docker exec $pg psql -U $u -d $db -c @"
SELECT DISTINCT ON (symbol, interval)
       symbol, interval, bar_time, close, source
FROM candles
WHERE symbol IN ('RELIANCE', 'TCS', 'INFY')
  AND bar_time::date = CURRENT_DATE
ORDER BY symbol, interval, bar_time DESC;
"@
```

| symbol | interval | T0 close | T1 close | source | PASS |
|--------|----------|----------|----------|--------|------|
| RELIANCE | minute | | | | |
| RELIANCE | 5minute | | | | |
| RELIANCE | 15minute | | | | |
| TCS | minute | | | | |
| TCS | 5minute | | | | |
| TCS | 15minute | | | | |
| INFY | minute | | | | |
| INFY | 5minute | | | | |
| INFY | 15minute | | | | |

### 1C. Interval activity — bars in last 10 minutes (optional)

```sql
SELECT symbol,
       interval,
       COUNT(*) AS bars_last_10m
FROM candles
WHERE symbol IN ('RELIANCE', 'TCS', 'INFY')
  AND bar_time >= NOW() - INTERVAL '10 minutes'
GROUP BY symbol, interval
ORDER BY symbol, interval;
```

**PASS:** **minute** counts increasing during active ticks; **5minute** / **15minute** update when bucket rolls.

### 1D. Post-restart durability (strong 1D.1 proof)

After **backend restart** (same session, flags still on, m.Stock still connected):

```sql
SELECT symbol, interval, MAX(bar_time) AS latest_bucket
FROM candles
WHERE symbol IN ('RELIANCE', 'TCS', 'INFY')
  AND bar_time::date = CURRENT_DATE
GROUP BY symbol, interval
ORDER BY symbol, interval;
```

**PASS:** Same **9 rows** still present with today’s buckets — live session data **survived** restart.

---

## 2. API — Platform tail (5minute fast)

Every **~2–5 minutes** during session:

```powershell
foreach ($sym in 'RELIANCE','TCS','INFY') {
  $c = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/$sym?interval=5minute&depth=fast"
  $tail = $c.candles[-1]
  [PSCustomObject]@{
    sym     = $sym
    source  = $c.chartSource
    bars    = $c.candles.Count
    tailTime = $tail.time
    close   = $tail.close
  }
}
```

| sym | T0 chartSource | T0 tail (today?) | T1 close changed? | PASS |
|-----|----------------|------------------|---------------------|------|
| RELIANCE | Platform | | | |
| TCS | Platform | | | |
| INFY | Platform | | | |

Repeat for **minute** / **15minute** if any FAIL on 5m:

```powershell
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/RELIANCE?interval=minute&depth=fast' | Select name, chartSource, @{n='last';e={$_.candles[-1]}}
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/RELIANCE?interval=15minute&depth=fast' | Select name, chartSource, @{n='last';e={$_.candles[-1]}}
```

---

## 3. Redis — chart keys

```powershell
$redis = 'automation-trading-application-redis-1'
foreach ($sym in 'RELIANCE','TCS','INFY') {
  docker exec $redis redis-cli TTL "chart:${sym}:5minute:full"
  docker exec $redis redis-cli --raw GET "chart:${sym}:5minute:full" | Select-Object -First 1
}
```

**PASS:** Keys exist; TTL > 0 during session; payload **differs** between T0 and T1 (hash or manual compare).

| Key | T0 present | T1 changed | PASS |
|-----|------------|------------|------|
| chart:RELIANCE:5minute:full | | | |
| chart:TCS:5minute:full | | | |
| chart:INFY:5minute:full | | | |

---

## 4. SignalR — `ChartHub.CandleUpdated` (primary 1D.1 proof)

Hub: `http://127.0.0.1:45211/hubs/chart`  
Event: **`CandleUpdated`**  
Client must call hub **`Subscribe(symbol, interval)`** per symbol.

```powershell
node tests/perf/signalr-fanout.mjs --hub http://127.0.0.1:45211/hubs/chart --symbol RELIANCE --clients 1
```

| Symbol | interval | Events received (session) | PASS |
|--------|----------|---------------------------|------|
| RELIANCE | 5minute | | |
| TCS | 5minute | | |
| INFY | 5minute | | |

**PASS:** At least one **`CandleUpdated`** per canary during market hours (5m test acceptable; minute/15m optional).

---

## 5. Explicit non-goals (1D.1)

| Item | In scope for 1D.1? |
|------|---------------------|
| Angular chart updates without refresh | **No** → 1D.2 |
| `chartLive` on `/hubs/market-chart` | **No** |
| Full board 65 symbols live | **No** until stages 2–3 pass |
| Dhan as primary candle writer | **No** — m.Stock worker path |

---

## 6. Verdict

**Stage 1 (max symbols = 3)** — all must be **PASS** to sign 1D.1:

- [ ] SQL **1A** — 9 rows today; buckets advance T0 → T1  
- [ ] SQL **1B** — tail `close` moves; worker `source`  
- [ ] SQL **1D** — today’s rows survive backend restart (recommended)  
- [ ] API — `chartSource=Platform`, tail is today, close moves  
- [ ] Redis — keys live and changing  
- [ ] SignalR — `CandleUpdated` for three canaries  

**Result:** ☐ **PASS** &nbsp; ☐ **FAIL** (attach triage notes)

**Failures / gaps:**

```
(paste)
```

**Next rollout step (only if PASS):**

| Stage | `PlatformEquityLiveMaxSymbols` | When |
|-------|-------------------------------|------|
| 2 | **10** | After stage 1 PASS + new session |
| 3 | **65** | After stage 2 PASS |

**After full 1D.1 rollout (stages 1–3 PASS):** begin **1D.2** (ChartHub → Angular) — not before Stage 2/3.

**Stage 1 signed:** `docs/phase1d.1/evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md`

---

## 7. Log entry (copy to `PHASE-EXECUTION-LOG.md` on PASS)

```markdown
### Phase 1D.1 — Equity live Platform pipeline — PASS
- **Date (IST):** YYYY-MM-DD
- **Stage:** PlatformEquityLiveMaxSymbols=3 (RELIANCE, TCS, INFY)
- **Evidence:** docs/phase1d.1/PHASE-1D.1-SIGN-OFF-TEMPLATE.md (filled) or attached export
- **SQL:** 9× today rows (minute/5m/15m × 3 symbols); tail advanced; post-restart durable
- **SignalR:** CandleUpdated received for canaries
- **Broker:** m.Stock primary; Dhan fallback unchanged
- **Next:** Stage 2 (max=10) on next validated session; 1D.2 UI merge queued after stage 1 or 3 per plan
```

**Signed:** _________________________ **Date:** __________