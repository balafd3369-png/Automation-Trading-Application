# Market open — platform health audit (read-only)

**Goal #1 tomorrow is not live feed.** Prove static + open-session correctness first:

```text
Charts correct → Zones correct → Board correct → Indices correct → Representative stocks correct
```

Only then: live feed (ticks, candles, SignalR, Platform completeness during session).

**Frozen:** No Redis rollout, no Timescale schema/worker changes, no architecture redesign — **audit and evidence only.**

**Baseline:** App on `http://127.0.0.1:45211` · Stage 2 env · `Chart__DataPlane=Platform` where applicable.

---

## Priority order (morning)

| Phase | What | Pass bar |
|-------|------|----------|
| **A** | Zone correctness | `.\scripts\verify-board-zones.ps1` → **70/70** formula match (or documented exceptions) |
| **B** | Chart completeness (indices) | `GET /api/platform/chart-completeness/audit/indices?interval=5minute` → NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY, SENSEX **Pass** |
| **C** | Board vs chart parity (indices) | Header ≈ board `last` ≈ chart last close · **≤0.1%** PASS · **≤0.5%** WARN |
| **D** | Representative equities | RELIANCE, HDFCBANK, ICICIBANK, INFY, TCS, SBIN — chart loads, zones verified, board sane |
| **Live** | Feed audit | Only after A–D signoff for reference symbols |

**Do not assume:** NIFTY PASS ≠ full product PASS. Tonight: NIFTY zones trusted; BANKNIFTY + SBIN known `zonesVerified=false`.

---

## NIFTY + BANKNIFTY checkpoints (required)

Run at **09:20**, **09:30**, **09:45 IST** (save output each time):

```powershell
cd Automation-Trading-Application
.\scripts\verify-market-open.ps1 -Checkpoint 0920
.\scripts\verify-market-open.ps1 -Checkpoint 0930
.\scripts\verify-market-open.ps1 -Checkpoint 0945
```

(Alternative: `market-open-platform-health-audit.ps1 -PriorityOnly`.)

Optional full board (after priority PASS):

```powershell
.\scripts\market-open-platform-health-audit.ps1 -Checkpoint "09:45" -FullBoard
```

### Per-checkpoint collect (NIFTY, BANKNIFTY)

1. **Board** — `last`, `todayOpen`, yesterday + 2-day OHLC, B2…S2, `zonesVerified`, `zoneSource`
2. **Chart** — first 5m bar, latest bar, last close, `chartSource`
3. **Parity** — board `last` vs chart last candle close vs chart `last` (script computes %)
4. **Zones** — embedded in script (formula recompute)
5. **Completeness** — per symbol API; use `-TodaySession` during live hours for **today’s** bar count
6. **Failures** — script lists `failReason` from zone-health; triage via decision tree, **no drive-by fixes**

### Platform / Redis signoff rule

Proceed with Platform/Redis roadmap **only if** at a checkpoint:

| Symbol | Chart | Zones | Completeness | Price parity | Overall |
|--------|-------|-------|--------------|--------------|---------|
| NIFTY | PASS | PASS | PASS | PASS | PASS |
| BANKNIFTY | PASS | PASS | PASS | PASS | PASS |

---

## Phase A — Zones

```powershell
.\scripts\verify-board-zones.ps1 | Tee-Object -FilePath ".\docs\phase1d.1\evidence\zone-verify-$(Get-Date -Format yyyyMMdd-HHmm).log"
```

```powershell
$h = Invoke-RestMethod http://127.0.0.1:45211/api/board/zone-health
$h.verifiedCount; $h.failedCount; ($h.verifiedCount + $h.failedCount)
$h.rows | Where-Object { -not $_.zonesVerified } | Format-Table name,failReason,zoneSource,todayOpen,yesterdayHigh,yesterdayLow
```

**Tonight reference:** 68 verified, 2 failed (BANKNIFTY `today-open-off-scale`, SBIN `today-open-off-scale`).

---

## Phase B — Chart completeness

```http
GET /api/platform/chart-completeness/audit/indices?interval=5minute
```

Per symbol:

```http
GET /api/platform/chart-completeness/NIFTY?interval=5minute
GET /api/platform/chart-completeness/BANKNIFTY?interval=5minute
```

Live **today** session (optional `date=yyyy-MM-dd` IST session date):

```http
GET /api/platform/chart-completeness/NIFTY?interval=5minute&date=2026-11-24
```

**Pass:** `verdict=Pass`, `platformTrusted=true`, completeness ≥ 95%.

---

## Phase C — Parity (indices)

Symbols: NIFTY, BANKNIFTY, FINNIFTY, SENSEX, MIDCPNIFTY.

```powershell
.\scripts\market-open-platform-health-audit.ps1 -Checkpoint "parity" -Symbols NIFTY,BANKNIFTY,FINNIFTY,SENSEX,MIDCPNIFTY
```

**Note:** UI header uses board row + chart-close rule when closed; during live session, compare **board `last`** to **latest 5m close** from `GET /api/board/chart/{name}`.

**After hours:** board `last` may be **VerifiedClose** while chart tail is **Platform session close** — expect **price parity FAIL** until the cash session is open or header parity rules align. During **09:20–09:45** live checks, parity should be **PASS** (≤0.1%).

---

## Phase D — Representative stocks

```powershell
.\scripts\market-open-platform-health-audit.ps1 -Checkpoint "stocks" -Symbols RELIANCE,HDFCBANK,ICICIBANK,INFY,TCS,SBIN
```

---

## Cursor prompt (full board, after open)

Paste when ready for fleet audit:

```text
MARKET OPEN PLATFORM HEALTH AUDIT

Audit the entire board universe.

For every index and tracked stock:
1. Chart completeness status.
2. zonesVerified status.
3. Header vs chart close parity.
4. Missing OHLC inputs.
5. Zone failure reason.
6. Chart failure reason.
7. Platform trusted status.

Generate PASS / WARN / FAIL groupings.

Provide: total symbols, PASS count, WARN count, FAIL count.

Prioritize: NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY, SENSEX, RELIANCE, HDFCBANK, ICICIBANK, INFY, TCS, SBIN.

Deliver a ranked list of remaining blockers before live-feed signoff.

Audit only. No Redis. No Timescale changes. No architecture redesign.
```

Or run:

```powershell
.\scripts\market-open-platform-health-audit.ps1 -FullBoard -Checkpoint "fleet"
```

---

## Failure triage (audit → smallest fix)

| Symptom | Likely cause | Code path |
|---------|----------------|-----------|
| `today-open-off-scale` | `todayOpen` vs live anchor > 22% (index) or 35% (equity) | `ZoneOhlcConsistency.Verify` → `MockMarketService.ApplyHistory` |
| `session-ohlc-off-scale` | Daily OHLC vs anchor | Same |
| `zonesVerified=false`, levels 0 | Verify failed; OHLC not applied | `ToSnapshot` zeros published zones |
| Completeness Fail | Timescale bar gap | `PlatformChartCompletenessService`, backfill `scripts/backfill-closed-session-5m.ps1` |
| Parity Fail | Header/chart source split | `app.component` `displayLast`, chart provider fallback |
| SENSEX 0 bars | Broker historical token (known) | `PlatformHistoryBackfillService` — separate track |

**Policy:** Failed item → `STAGE-2-FAILED-GATE-DECISION-TREE.md` → **that gate only** → document → stop (no drive-by fixes).

---

## Pre-open operator checklist

1. m.Stock OTP + broker session healthy  
2. If prior session incomplete: `.\scripts\backfill-closed-session-5m.ps1 -Days 12`  
3. App up: `GET http://127.0.0.1:45211/api/board`  
4. Run Phase A → B → C → D → NIFTY/BANKNIFTY triple checkpoint  
5. Archive logs under `docs/phase1d.1/evidence/`  
6. **Then** Stage 2 live-feed gates per `STAGE-2-ONE-PAGE-RUNBOOK.md`

---

## Related

- [`CHART-COMPLETENESS-GATE.md`](./CHART-COMPLETENESS-GATE.md)
- [`STAGE-2-ONE-PAGE-RUNBOOK.md`](./STAGE-2-ONE-PAGE-RUNBOOK.md)
- [`STAGE-2-FAILED-GATE-DECISION-TREE.md`](./STAGE-2-FAILED-GATE-DECISION-TREE.md)
- Scripts: `scripts/verify-board-zones.ps1`, `scripts/market-open-platform-health-audit.ps1`