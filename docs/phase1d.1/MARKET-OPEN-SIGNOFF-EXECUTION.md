# Phase 1D.1 — Market open signoff execution

**Scheduled:** Next NSE cash session · **09:20 / 09:30 / 09:45 IST**

**Context:** Architecture frozen.

**DO NOT:**

- Redesign architecture
- Change strategy formulas or B2/B1/S/S1/S2 calculations
- Redis rollout · Timescale promotion · SignalR · MarketDataWorker changes

**Tomorrow’s objective:** Evidence-based signoff only.

---

## Step 1 — 09:20 audit

```powershell
cd Automation-Trading-Application
.\scripts\verify-market-open.ps1 -Checkpoint 0920
```

**Collect:**

- `docs/phase1d.1/MARKET-OPEN-SIGNOFF.md`
- `docs/phase1d.1/evidence/market-open-0920.json`
- `docs/verification/YYYYMMDD-open.md`

**Review:** NIFTY · BANKNIFTY

---

## Step 2 — Failure triage

For every **FAIL**, record:

| Field | |
|-------|---|
| Symbol | |
| Failure category | ZONE · COMPLETENESS · PRICE PARITY · CHART · INPUT |
| Evidence | |
| Responsible file | |
| Responsible method | |
| Smallest safe fix | |

Use report failure table + `STAGE-2-FAILED-GATE-DECISION-TREE.md`.

---

## Step 3 — Fix only proven failures

Minimal targeted fixes only. No architecture, refactors, or platform redesign.

Examples: wrong `todayOpen` · missing `zoneSource` · `zonesVerified=false` · parity · completeness.

---

## Step 4 — Re-run 09:20

```powershell
.\scripts\verify-market-open.ps1 -Checkpoint 0920
```

Document **Before / After** comparison.

---

## Step 5 — 09:30 validation

```powershell
.\scripts\verify-market-open.ps1 -Checkpoint 0930
```

**Require:** NIFTY **PASS** · BANKNIFTY **PASS** (chart, zones, completeness, parity).

---

## Step 6 — 09:45 validation

```powershell
.\scripts\verify-market-open.ps1 -Checkpoint 0945
```

**Require:** NIFTY **PASS** · BANKNIFTY **PASS**.

---

## Signoff requirements

| Symbol | Chart | Zones | Completeness | Price parity |
|--------|-------|-------|--------------|--------------|
| **NIFTY** | PASS | PASS | PASS | PASS |
| **BANKNIFTY** | PASS | PASS | PASS | PASS |

---

## Final report (Cursor / operator)

1. PASS/WARN/FAIL table (Symbol · Chart · Zones · Parity · Completeness · Overall)
2. Remaining failures
3. Files changed (if any fixes)
4. Evidence locations
5. **Go / No-Go**

| Decision | Meaning |
|----------|---------|
| **GO** | Platform roadmap may continue |
| **NO-GO** | Platform roadmap remains blocked |

**Evidence first. PASS/FAIL only. No assumptions.**

**After GO (NIFTY + BANKNIFTY):** Phase 1A.2 SENSEX only — [`../phases/PHASE-1A.2-SENSEX-EXECUTION-PROMPT.md`](../phases/PHASE-1A.2-SENSEX-EXECUTION-PROMPT.md). **Do not implement SENSEX before signoff.**

---

## Exit codes

`verify-market-open.ps1`: **0** PASS · **1** WARN · **2** FAIL

---

## Tonight baseline (pre-open)

- NIFTY zones trusted; after-hours **parity FAIL** expected until live session
- BANKNIFTY `zonesVerified=false` (`today-open-off-scale`) — **must PASS at open**
- Scripts: `verify-market-open.ps1` · [`DAILY-VERIFICATION-FRAMEWORK.md`](../verification/DAILY-VERIFICATION-FRAMEWORK.md)