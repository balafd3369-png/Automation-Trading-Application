# Agent C — Phase 1D.1 equity live pipeline gate

**Rollout status (formal):** `docs/phase1d.1/PHASE-1D.1-ROLLOUT-STATUS.md`  
**Brief:** `docs/phases/PHASE-1D.1-EQUITY-LIVE-PIPELINE-AGENT-B-BRIEF.md`  
**Next session (start here):** `docs/phase1d.1/AGENT-C-NEXT-SESSION.md` (Stage **2**)  
**Stage 2 checklist:** `docs/phase1d.1/STAGE-2-EVIDENCE-CHECKLIST.md`  
**Stage 2 sign-off:** `docs/phase1d.1/PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md`  
**Stage 1 sign-off (done):** `docs/phase1d.1/evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md`  
**Legacy template (3 symbols):** `docs/phase1d.1/PHASE-1D.1-SIGN-OFF-TEMPLATE.md`  
**When:** NSE cash session (**09:15–15:30 IST**), m.Stock **CONNECTED**, flags on.

**Policy:** No new backend features until this gate passes. **Do not** set `PlatformEquityLiveMaxSymbols=65` on the first live session.

| Stage | `PlatformEquityLiveMaxSymbols` | Live equity set |
|-------|-------------------------------|-----------------|
| 1 | **3** | **RELIANCE**, **TCS**, **INFY** (pilot canaries) |
| 2 | **10** | Phase 1B pilot list |
| 3 | **65** | Full `IndexUniverse.Equities` |

**1D.1 PASS** = durable tick → Timescale → Redis → **`ChartHub.CandleUpdated`** for canaries. UI refresh-free live = **1D.2** (out of scope here).

**Broker:** m.Stock **primary** (WS + pipeline); Dhan **fallback** (daily OHLC, zones, quote recovery only).

---

## Preconditions

```powershell
.\stop-app.ps1
$env:Chart__DataPlane = 'Platform'
$env:Chart__PlatformWorkerEnabled = 'true'
$env:Chart__PlatformEquityLiveEnabled = 'true'
$env:Chart__PlatformEquityLiveMaxSymbols = '3'
$env:Chart__PlatformWorkerDemoTicks = 'false'
.\start-app.ps1
```

- Phase **1C.1** historical PASS (Timescale rows for RELIANCE 5minute > 0).
- UI login + m.Stock OTP verified (`Invoke-RestMethod http://127.0.0.1:45211/api/broker/session` → connected).

---

## Automated / SQL

During session (repeat every few minutes for canaries):

```powershell
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0
# ~5 min
.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T1
```

**PASS (Stage 2):** **30 rows** (10 symbols × minute / 5minute / 15minute) with `latest_bucket` advancing T0 → T1.

| Check | Command / query | PASS |
|-------|-----------------|------|
| Tail moves | Re-run SQL + `SELECT close FROM candles … ORDER BY time DESC LIMIT 1` twice, ~2 min apart | New bucket or changing `close` |
| API tail | `GET /api/board/chart/RELIANCE?interval=5minute&depth=fast` | `chartSource=Platform`; last candle **today**; `close` changes |
| Redis | `chart:RELIANCE:5minute:full`, `chart:TCS:…`, `chart:INFY:…` | Keys present; payload changes during session |

Repeat API for **TCS**, **INFY**.

---

## SignalR smoke

```powershell
node tests/perf/signalr-fanout.mjs --hub http://127.0.0.1:45211/hubs/chart --symbol RELIANCE --clients 1
```

Expect **`CandleUpdated`** for all three canaries during session (strongest 1D.1 proof; UI consumption not required).

---

## Manual (optional until 1D.2)

- Open RELIANCE Platform chart; note last bar close.
- Wait 2–5 minutes without Ctrl+F5; confirm close moves **or** document that UI still poll-patches (1D.2 gap).

**1D.1 backend PASS** does not require UI live if SQL + SignalR + post-restart API tail pass.

---

## Full board (when `PlatformEquityLiveMaxSymbols=65`)

- Compare equity token coverage to `IndexUniverse.Equities` (document any no-token symbol).
- Sample 5 random names from board — today’s MAX(time) non-null.

---

## Sign-off

- [ ] All PASS rows above checked
- [ ] Gaps noted (WS chunking, excluded symbols)
- [ ] `PHASE-EXECUTION-LOG.md` entry **1D.1 PASS** with date and evidence links