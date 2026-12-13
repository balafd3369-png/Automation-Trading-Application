# Stage 2 — one-page runbook (measurement only)

**On screen for this session only.**  
**Governance:** [`PHASE-1D.1-ROLLOUT-STATUS.md`](./PHASE-1D.1-ROLLOUT-STATUS.md) · `feature/market-data-platform` @ `40a278f`  
**Mode:** Measurement and sign-off — no engineering unless a gate **FAILs**

**Stage 1 proved live ingest (3 symbols).** This session does **not** re-ask “do we get ticks?” It asks: **does the same pipeline stay healthy at 10 symbols?** Stage 3 later: **65 symbols.** PASS → Stage 3; FAIL → decision tree → that gate only → stop.

| 1C | 1C.1 | Stage 1 | **Stage 2** | Stage 3 | 1D.2 |
|:--:|:----:|:-------:|:-----------:|:-------:|:----:|
| ✅ | ✅ | ✅ PASS | 🎯 **NOW** | ⏳ | 🔒 |

**Frozen:** ❌ MaxSymbols=65 · Stage 3 · 1D.2 · ChartHub · auto-refresh · arch · parser · new features

**Working flow:**

```text
ROLLOUT-STATUS → this runbook → Startup → OTP → T0 → ~5m → T1
  → validate-stage2-six-gates.ps1 → SignalR×10
  → SIGN-OFF-CHECKLIST → SIGN-OFF-EVIDENCE-TEMPLATE → STAGE-2-SIGN-OFF-TEMPLATE
  → evidence archive → PHASE-EXECUTION-LOG
```

---

## 1 · Startup

```powershell
cd "c:\Users\DELL\OneDrive - ChampionX\Desktop\bala\trade with beast\Automation-Trading-Application"
.\stop-app.ps1
$env:ASPNETCORE_ENVIRONMENT = 'Development'
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '10'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\scripts\start-backend-tee-session.ps1
```

- [ ] m.Stock **CONNECTED** (OTP on UI)  
- [ ] Optional: `Invoke-RestMethod http://127.0.0.1:45211/api/broker/session` → connected

**Pilots (10):** RELIANCE · TCS · INFY · HDFCBANK · ICICIBANK · SBIN · ITC · LT · BHARTIARTL · KOTAKBANK

---

## 2 · T0 / T1 (exact commands)

**T0** — run once OTP is good and ~2 min of ticks have flowed:

```powershell
cd "c:\Users\DELL\OneDrive - ChampionX\Desktop\bala\trade with beast\Automation-Trading-Application"
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0 | Tee-Object -FilePath "docs\phase1d.1\evidence\stage2-T0-$(Get-Date -Format yyyyMMdd-HHmm).txt"
```

**Wait ~5 minutes** (NSE cash window; **do not** change env flags).

**T1:**

```powershell
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T1 | Tee-Object -FilePath "docs\phase1d.1\evidence\stage2-T1-$(Get-Date -Format yyyyMMdd-HHmm).txt"
```

**Metrics snapshot** (paste into sign-off):

```powershell
(Invoke-WebRequest http://127.0.0.1:45211/metrics -UseBasicParsing).Content |
  Select-String 'market_ticks_total|worker_candle_builds_total|market_feed_freshness_seconds|ws_reconnects_total'
```

**SignalR** (from repo root; 45s × 10):

```powershell
cd tests\perf
foreach ($s in 'RELIANCE','TCS','INFY','HDFCBANK','ICICIBANK','SBIN','ITC','LT','BHARTIARTL','KOTAKBANK') {
  node signalr-fanout.mjs -BaseUrl http://127.0.0.1:45211 -Symbol $s -Clients 1 -DurationSec 45
}
```

---

## 3 · PASS bar (verify only these)

| Gate | Criterion | ☐ |
|------|-----------|---|
| **SQL 1A** | **30** rows today; T0→T1 advance | |
| **SQL 1B** | **30** tails; `mstock-worker` | |
| **API** | `Platform` + today × **10** | |
| **Redis** | `payloadSha16` changes T0→T1 × **10** | |
| **SignalR** | `messages` > 0 × **10** | |
| **Metrics** | ticks/builds up; freshness low; no regression | |

→ [`STAGE-2-SIX-GATES-VALIDATION.md`](./STAGE-2-SIX-GATES-VALIDATION.md) (six gates) · optional: `..\..\scripts\validate-stage2-six-gates.ps1 -T0Path ... -T1Path ...`  
→ [`STAGE-2-SIGN-OFF-CHECKLIST.md`](./STAGE-2-SIGN-OFF-CHECKLIST.md) → [`evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md`](./evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md) → [`PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md`](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md)  
→ `evidence/session-YYYY-MM-DD-stage2-gates.md` → [`PHASE-EXECUTION-LOG.md`](../PHASE-EXECUTION-LOG.md)

---

## 4 · Failed-gate decision tree (scope = one gate only)

```text
ANY FAIL?
│
├─ SQL 1A (<30 rows / not today / no T0→T1 advance)
│    ├─ Market closed? → reschedule session (not a code fail)
│    ├─ Row count <30 for one symbol? → that symbol only: API chart, worker subscribe log, token in pilot list
│    └─ Else → one SQL symbol+interval: Timescale row insert path (worker), not full arch review
│
├─ SQL 1B (source ≠ mstock-worker)
│    ├─ Single symbol stale source? → tail row for that symbol; historical backfill vs live overwrite
│    └─ All wrong source? → worker running + live window + pipeline source constant (narrow)
│
├─ API (not Platform / not today)
│    ├─ One symbol? → GET that symbol fast depth; compare SQL tail same symbol
│    ├─ chartSource wrong? → Chart__DataPlane=Platform only (env); no UI work
│    └─ today missing? → SQL 1A for that symbol; Redis key TTL
│
├─ Redis (payloadSha16 unchanged T0→T1)
│    ├─ TTL -1 / missing key? → preload refresh metric; worker builds for that symbol
│    ├─ One symbol flat? → ticks for that token; grep unknownToken / notLive
│    └─ All flat? → market_feed_freshness; worker ingest flush (grep-worker-log)
│
├─ SignalR (messages = 0)
│    ├─ One symbol? → Subscribe(symbol,5minute); hub up; SQL/Redis moving for that symbol
│    ├─ All zero but metrics OK? → hub URL, 45s window, cash session activity
│    └─ Do not open 1D.2 Angular wiring
│
└─ Metrics (stale / flat / reconnect storm)
     ├─ freshness high / ticks flat → broker session, WS log (LOGIN, ticksAccepted), OTP
     ├─ ws_reconnects climbing → tee log Close/idle; subscription limit text (gate: subscribe only)
     └─ builds flat, ticks OK → pipeline metric path only (not parser unless parse gate implied)

STOP: Do not open MaxSymbols=65, 1D.2, parser, or new features unless tree leads to a
      single documented defect for that gate. Record FAIL in sign-off; fix in a later session if needed.
```

Detail reference: [`CAPTURE-WORKER-LOGS.md`](./CAPTURE-WORKER-LOGS.md) · `.\scripts\grep-worker-log.ps1`

---

## 5 · After Stage 2 PASS

Stage 2 PASS → Stage 3 (65) → Stage 3 PASS → 1D.2 → ChartHub → Angular → live charts