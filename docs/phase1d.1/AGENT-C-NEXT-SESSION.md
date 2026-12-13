# Agent C — Next NSE session (Phase 1D.1 **Stage 2**)

**Stage 1:** ☑ **PASS** (2026-11-23) — [signed evidence](./evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md)  
**When:** 09:15–15:30 IST, Mon–Fri  
**Runbook:** [STAGE-2-AGENT-C.md](./STAGE-2-AGENT-C.md)  
**Checklist:** [STAGE-2-EVIDENCE-CHECKLIST.md](./STAGE-2-EVIDENCE-CHECKLIST.md)  
**Sign-off:** [PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md)  
**Prerequisite:** Stage 1 signed; code frozen (no new features)

Design is settled. **1D.1 is a measurement exercise, not a development exercise.**

### Team instruction (Stage 2)

1. **New cash session** with `PlatformEquityLiveMaxSymbols=**10**` (not 65).
2. Run `.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0` then T1 (~5 min apart).
3. SignalR fan-out for all **10** pilot symbols; fill sign-off copy for Stage 2.

**Agent C must NOT**

- Tune or patch code during the session
- Change feature flags mid-test (no flipping `MaxSymbols` or toggling equity live while collecting T0/T1)
- Jump to `PlatformEquityLiveMaxSymbols=65`
- Fail 1D.1 because the browser needs refresh or Angular does not subscribe to `ChartHub`
- Start 1D.2, hub consolidation, or new architecture work

**Agent C must**

- Collect T0 / T1 evidence for **RELIANCE**, **TCS**, **INFY** against all **five** gates (SQL 1A, SQL 1B, Redis, API, SignalR)
- Fill `PHASE-1D.1-SIGN-OFF-TEMPLATE.md`; paste outputs for triage if any gate is unclear
- Sign **Stage 1 PASS** only when all five pass — then authorize Stage 2 on a **later** session

**Outside market hours:** no new code, no new features, no redesign.

---

## Stage 1 config (only)

| Setting | Value |
|---------|--------|
| `PlatformEquityLiveEnabled` | `true` |
| `PlatformEquityLiveMaxSymbols` | **3** — not 10, not 65 |
| Live equities | **RELIANCE**, **TCS**, **INFY** |

```powershell
.\stop-app.ps1
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '3'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\start-app.ps1
```

- m.Stock **CONNECTED** (OTP on UI) before expecting ticks  
- Note worker log: `MarketDataWorker subscribe: tokenCount=... equitiesMissingToken=...`

### Market open — manual spot check (~5–10 min, backend only)

**Not UI / not 1D.2.** Scope: **RELIANCE, TCS, INFY** only — not WIPRO, MARUTI, or 65 names.

1. **m.Stock = Connected** on broker/login — if not, **STOP**.
2. Open those three symbols on board (sanity: chart loads, zones visible — **ignore** auto-refresh).
3. **API T0/T1** (~5 min apart):

```powershell
foreach ($sym in 'RELIANCE','TCS','INFY') {
  $c = Invoke-RestMethod "http://127.0.0.1:45211/api/board/chart/$sym?interval=5minute&depth=fast"
  $t = $c.candles[-1]
  [PSCustomObject]@{ sym=$sym; source=$c.chartSource; tailTime=$t.time; close=$t.close }
}
```

**On track:** `chartSource=Platform`; tail is **today**; at T1 **time and/or close** moves.

4. **Backend log:** `MarketDataWorker subscribe` after connect; pipeline activity (no need to prove Angular).

5. For formal PASS still collect full gates: SQL 1A/1B, Redis, **SignalR `CandleUpdated`** — see sign-off template.

---

## Pipeline under test

```text
m.Stock WS → PlatformCandlePipeline → Timescale → Redis → ChartHub.CandleUpdated
```

---

## Required PASS evidence (all five)

Take **T0** soon after open (stable ticks), **T1** ~5+ minutes later (market still open).

### 1. SQL 1A

- **9 rows:** RELIANCE / TCS / INFY × `minute`, `5minute`, `15minute`, `time::date = CURRENT_DATE`
- **T0 → T1:** `MAX(time)` and/or bar counts **advance**

See sign-off template § SQL 1A.

### 2. SQL 1B

- Latest row per symbol×interval: **`source` = `mstock-worker`**
- **`close`** changes between T0 and T1 (minute / 5m minimum)

### 3. Redis

Keys must exist and **payload differs** T0 vs T1:

```text
chart:RELIANCE:5minute:full
chart:TCS:5minute:full
chart:INFY:5minute:full
```

### 4. API

`GET /api/board/chart/{sym}?interval=5minute&depth=fast`

- `chartSource` = **Platform**
- Latest candle is **today** (current session)
- Tail **advances** during session (re-poll at T1)

### 5. SignalR

Hub: `/hubs/chart` — event **`CandleUpdated`**

Received during session for **RELIANCE**, **TCS**, **INFY** (subscribe per symbol; 5minute acceptable).

---

## Verdict

| Outcome | Action |
|---------|--------|
| **All five PASS** | **Phase 1D.1 Stage 1 = PASS** — sign template; log in `PHASE-EXECUTION-LOG.md` |
| Any FAIL | Triage from evidence; **do not** bump to Stage 2 |

---

## Explicitly NOT a blocker (1D.2)

| Item | Phase |
|------|--------|
| Chart moves without refresh | 1D.2 |
| Angular `ChartHub` subscription | 1D.2 |
| ChartHub → UI live merge | 1D.2 |
| `market-chart` hub consolidation | 1D.2 |

**Backend green, browser still needs refresh:**

```text
1D.1 PASS
1D.2 OPEN
```

---

## Rollout (after Stage 1 PASS only)

```text
Stage 1   MaxSymbols=3   RELIANCE, TCS, INFY     → PASS → Stage 2
Stage 2   MaxSymbols=10  Phase 1B pilot list      → PASS → Stage 3
Stage 3   MaxSymbols=65  full board               → PASS → Phase 1D.2
```

Each stage = **new session** + new sign-off. **Broker:** m.Stock primary; Dhan fallback (quotes/zones) unchanged.

---

## References

- Checklist: `AGENT-C-CHECKLIST.md`
- Sign-off tables + SQL: `PHASE-1D.1-SIGN-OFF-TEMPLATE.md`
- Operator flags: `LIVE-EQUITY-RUNBOOK.md`
- Brief: `docs/phases/PHASE-1D.1-EQUITY-LIVE-PIPELINE-AGENT-B-BRIEF.md`