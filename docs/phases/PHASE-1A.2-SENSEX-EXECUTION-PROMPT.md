# Phase 1A.2 — SENSEX Platform implementation (post–signoff)

**Do not start until NIFTY + BANKNIFTY market-open signoff PASS.**

**Tonight (frozen):** No SENSEX implementation. See [`../phase1d.1/SENSEX-NIFTY-PLATFORM-GAP-ANALYSIS.md`](../phase1d.1/SENSEX-NIFTY-PLATFORM-GAP-ANALYSIS.md).

---

## Prerequisite (GO gate)

From `verify-market-open.ps1` checkpoints **0920 / 0930 / 0945**:

| Symbol | Chart | Completeness | Zones | Parity |
|--------|-------|--------------|-------|--------|
| **NIFTY** | PASS | PASS | PASS | PASS |
| **BANKNIFTY** | PASS | PASS | PASS | PASS |

If **NO-GO** → stay on signoff / triage; **do not** open 1A.2.

---

## Cursor prompt (paste after prerequisite met)

```text
PHASE 1A.2 – SENSEX PLATFORM IMPLEMENTATION

Prerequisite:

NIFTY PASS
BANKNIFTY PASS

on:
- Chart
- Completeness
- Zones
- Parity

Objective:

Make SENSEX follow the same Platform path as NIFTY.

Current known state:

NIFTY
✅ Platform
✅ Completeness PASS
✅ Timescale history
✅ Chart parity

SENSEX
❌ Completeness 0/75
❌ Not in PlatformSymbols
❌ Timescale 5m history missing
❌ Platform chart trust not established

Implement the smallest safe change set.

Tasks:

1. Fix historical ingest for SENSEX
- Investigate m.Stock BSE token path
- If broker limitation exists, use Dhan historical source (securityId 51)
- Write into Timescale using existing candle schema

2. Backfill SENSEX 5-minute history
- Produce complete sessions
- Verify expected bar counts

3. Add SENSEX to PlatformSymbols

4. Include SENSEX in:
- chart completeness audit
- audit/indices
- market-open verification
- market-close verification

5. Verify:
- Completeness PASS
- Platform trusted
- Header parity
- Chart renders

Deliver:

A. Files changed
B. Backfill evidence
C. Timescale counts
D. Completeness audit
E. PASS/FAIL: Is SENSEX now equivalent to NIFTY?

Constraints:
- Do not change NIFTY behavior
- Do not change zone formulas
- No Redis/SignalR/live-feed scope unless already required for ingest
- Smallest safe diff only
```

---

## Sequence (operator)

```text
Tomorrow 09:20 / 09:30 / 09:45  →  NIFTY + BANKNIFTY signoff
        ↓ GO
Phase 1A.2 SENSEX (this prompt)
        ↓
Stage 2 Platform roadmap (per runbook)
```

**SENSEX does not block tomorrow’s market-open validation.**