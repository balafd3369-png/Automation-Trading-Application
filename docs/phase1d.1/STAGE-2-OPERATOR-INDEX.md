# Stage 2 — operator index (frozen)

Rollout package complete. **Next action:** execute runbook on next NSE cash session; collect sign-off evidence.

## Measurement artifacts (frozen)

| Layer | Path |
|-------|------|
| Governance | [`PHASE-1D.1-ROLLOUT-STATUS.md`](./PHASE-1D.1-ROLLOUT-STATUS.md) |
| Operator entry | [`STAGE-2-OPERATOR-INDEX.md`](./STAGE-2-OPERATOR-INDEX.md) (this file) |
| Session execution | [`STAGE-2-ONE-PAGE-RUNBOOK.md`](./STAGE-2-ONE-PAGE-RUNBOOK.md) |
| Gate validation | [`STAGE-2-SIX-GATES-VALIDATION.md`](./STAGE-2-SIX-GATES-VALIDATION.md) · [`../../scripts/validate-stage2-six-gates.ps1`](../../scripts/validate-stage2-six-gates.ps1) |
| PASS / FAIL | [`STAGE-2-SIGN-OFF-CHECKLIST.md`](./STAGE-2-SIGN-OFF-CHECKLIST.md) |
| Evidence package | [`evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md`](./evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md) then [`PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md`](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md) |
| Gate triage | [`STAGE-2-FAILED-GATE-DECISION-TREE.md`](./STAGE-2-FAILED-GATE-DECISION-TREE.md) |
| **Pre–live-feed audit** | [`MARKET-OPEN-PLATFORM-HEALTH-AUDIT.md`](./MARKET-OPEN-PLATFORM-HEALTH-AUDIT.md) · `scripts/market-open-platform-health-audit.ps1` |
| **Daily verification** | [`../verification/DAILY-VERIFICATION-FRAMEWORK.md`](../verification/DAILY-VERIFICATION-FRAMEWORK.md) · `verify-market-open.ps1` · `verify-market-close.ps1` |
| **Tomorrow signoff** | [`MARKET-OPEN-SIGNOFF-EXECUTION.md`](./MARKET-OPEN-SIGNOFF-EXECUTION.md) — **09:20 / 09:30 / 09:45 IST** |
| **After GO → SENSEX** | [`../phases/PHASE-1A.2-SENSEX-EXECUTION-PROMPT.md`](../phases/PHASE-1A.2-SENSEX-EXECUTION-PROMPT.md) — **not before NIFTY/BANKNIFTY PASS** |

## Current status

| Item | Status |
|------|--------|
| 1C | PASS |
| 1C.1 | PASS |
| 1D.1 Stage 1 | PASS |
| **1D.1 Stage 2** | **READY FOR EXECUTION** (next NSE cash session) |
| 1D.1 Stage 3 | WAITING |
| 1D.2 | FROZEN |

**Baseline:** `feature/market-data-platform` @ `40a278f`

## Session objective

```text
Startup → OTP → T0 → ~5m → T1 → validate-stage2-six-gates.ps1 → SignalR×10
  → SIGN-OFF-CHECKLIST → SIGN-OFF-EVIDENCE-TEMPLATE → STAGE-2-SIGN-OFF-TEMPLATE
  → evidence archive → PHASE-EXECUTION-LOG
```

## PASS criteria (six only)

SQL 1A · SQL 1B · API · Redis · SignalR · Metrics

## Failure policy

```text
Failed gate → STAGE-2-FAILED-GATE-DECISION-TREE.md → that gate only → document → stop
```

## Frozen until Stage 2 + Stage 3 PASS

MaxSymbols=65 · Stage 3 execution · 1D.2 · Angular/ChartHub · auto-refresh · architecture · parser · new backend features

## After Stage 2 PASS

Stage 2 PASS → Stage 3 (65) → Stage 3 PASS → 1D.2 → ChartHub → Angular → live charts