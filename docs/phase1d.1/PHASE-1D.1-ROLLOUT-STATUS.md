# Phase 1D.1 — rollout status (formal record)

**Governance source of truth** for 1D.1 rollout.  
**Last updated:** 2026-11-25 20:12 IST  
**Mode:** Controlled rollout validation — measurement and sign-off only; no debugging unless a validation gate fails.  
**Baseline:** branch `feature/market-data-platform`, commit `40a278f`  
### Stage 2 operational documents

| Purpose | Document |
|---------|----------|
| Governance | [PHASE-1D.1-ROLLOUT-STATUS.md](./PHASE-1D.1-ROLLOUT-STATUS.md) (this file) |
| Operator entry | [STAGE-2-OPERATOR-INDEX.md](./STAGE-2-OPERATOR-INDEX.md) |
| Session execution | [STAGE-2-ONE-PAGE-RUNBOOK.md](./STAGE-2-ONE-PAGE-RUNBOOK.md) |
| Gate validation | [STAGE-2-SIX-GATES-VALIDATION.md](./STAGE-2-SIX-GATES-VALIDATION.md) · `scripts/validate-stage2-six-gates.ps1` |
| PASS/FAIL | [STAGE-2-SIGN-OFF-CHECKLIST.md](./STAGE-2-SIGN-OFF-CHECKLIST.md) |
| Evidence package | [evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md](./evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md) · [PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md) |
| Gate triage | [STAGE-2-FAILED-GATE-DECISION-TREE.md](./STAGE-2-FAILED-GATE-DECISION-TREE.md) |

**Stage 2 session workflow:**

```text
ROLLOUT-STATUS → RUNBOOK → Startup → OTP → T0 → ~5m → T1 → validate-stage2-six-gates.ps1 → SignalR×10
  → SIGN-OFF-CHECKLIST → SIGN-OFF-EVIDENCE-TEMPLATE → STAGE-2-SIGN-OFF-TEMPLATE → archive → PHASE-EXECUTION-LOG
```

**PASS bar (six only):** SQL 1A · SQL 1B · API · Redis · SignalR · Metrics (see runbook).  
**FAIL policy:** failed gate → decision tree → investigate **that gate only** → stop (no arch/parser/1D.2/Stage 3/new features unless tree says so).

## Current official state

| Item | Status |
|------|--------|
| 1C | ✅ PASS |
| 1C.1 | ✅ PASS |
| 1D.1 Stage 1 | ✅ PASS |
| 1D.1 Stage 2 | **READY FOR EXECUTION** (2026-11-26, next NSE cash session) |
| 1D.1 Stage 3 | ⏳ WAITING |
| 1D.2 | 🔒 FROZEN |

**Archived artifacts:** `evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md` · `evidence/session-2026-11-23-stage1-gates.md` · `../PHASE-EXECUTION-LOG.md` · this file.

**Only approved activity:** Stage 2 measurement (`MaxSymbols=10`) — one page: [STAGE-2-SESSION-CARD.md](./STAGE-2-SESSION-CARD.md) · detail: [STAGE-2-EVIDENCE-CHECKLIST.md](./STAGE-2-EVIDENCE-CHECKLIST.md).

## Explicit freeze (until Stage 2 + Stage 3 PASS)

- `PlatformEquityLiveMaxSymbols = 65`
- Phase 1D.2 / Angular ChartHub / auto-refresh charts
- Architecture changes, parser changes, new backend features
- **No debugging session** unless a gate fails — collect T0/T1 evidence only

## Current phase status (detail)

| Phase | Status |
|-------|--------|
| 1C Full board prime | ✅ **PASS** |
| 1C.1 Historical Platform (65 equities) | ✅ **PASS** |
| **1D.1 Stage 1** (`MaxSymbols=3`) | ✅ **PASS** |
| **1D.1 Stage 2** (`MaxSymbols=10`) | **READY FOR EXECUTION** (next NSE cash session) |
| **1D.1 Stage 3** (`MaxSymbols=65`) | ⏳ After Stage 2 PASS |
| **1D.2** ChartHub → Angular live UI | 🔒 **Not started** (explicitly out of 1D.1 gates) |

## Stage 1 — closing statement

The original live-ingest blocker is **eliminated**.

```text
m.Stock WS
  → LOGIN handshake
  → Binary Type-A stream
  → Parser (big-endian wire)
  → MarketDataWorker
  → PlatformCandlePipeline
  → Timescale
  → Redis
  → ChartHub.CandleUpdated
```

**Runtime evidence:** `market_ticks_total > 0`, `worker_candle_builds_total > 0`, `market_feed_freshness_seconds` ≈ 0s during session.

**Stage 1 gates (all PASS):** SQL 1A · SQL 1B · API · Redis (T0→T1) · SignalR (RELIANCE, TCS, INFY).

**Signed:** [`evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md`](./evidence/PHASE-1D.1-STAGE-1-SIGN-OFF-2026-11-23.md)  
**Detail:** [`evidence/session-2026-11-23-stage1-gates.md`](./evidence/session-2026-11-23-stage1-gates.md)  
**Branch / commit (Stage 1):** `feature/market-data-platform` @ `40a278f`

**Browser chart stale / manual refresh** is a **1D.2** concern and **must not** block 1D.1 sign-off.

## Stage 2 — next session

| Item | Value |
|------|--------|
| Env | `Chart__PlatformEquityLiveMaxSymbols = 10` (other Platform flags unchanged) |
| Pilot | `IndexUniverse.Phase1bPilotSymbols` (10 names) |
| Collect | `.\scripts\collect-phase1d1-gates.ps1 -Stage 2 -Label T0` then T1 (~5 min) |
| Checklist | [`STAGE-2-EVIDENCE-CHECKLIST.md`](./STAGE-2-EVIDENCE-CHECKLIST.md) |
| Sign-off | [`PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md`](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md) |

**PASS:** 30 SQL rows (10 × minute/5m/15m); API tails today; Redis `payloadSha16` changes; SignalR `CandleUpdated` on all 10; no metric regressions.

## Explicitly deferred (until Stage 2 + Stage 3 PASS)

- `PlatformEquityLiveMaxSymbols = 65` (Stage 3 only)
- Angular ChartHub integration
- Chart auto-refresh / UI merge
- Architecture changes on live path

→ **Phase 1D.2** after full 1D.1 rollout.

## Recommended milestone chain

```text
Stage 2 (10) → Agent C sign-off
       ↓
Stage 3 (65) → Agent C sign-off
       ↓
Phase 1D.2 → broker-style auto-moving charts
```

## Proven vs next question (Stage 1 evidence)

**Original live-feed / ingest issue: RESOLVED** (Stage 1 PASS)

```text
m.Stock WS → LOGIN → MarketDataWorker → PlatformCandlePipeline → Timescale → Redis → ChartHub.CandleUpdated
```

Live ticks and candle generation were demonstrated (`market_ticks_total`, `worker_candle_builds_total`, five gates).

**Still to validate:** pipeline health at scale — **3 → 10 (Stage 2) → 65 (Stage 3)**. Not whether ticks exist; whether the same path stays healthy with more symbols.

| Phase | Status |
|-------|--------|
| Debugging | **COMPLETE** |
| Rollout validation | **ACTIVE** |
| Immediate milestone | Stage 2 PASS |
| Next engineering | **None** until Stage 2 result known |

## 2026-11-25 session note (CLOSED)

| Item | Status |
|------|--------|
| Chart architecture | ✅ PASS |
| Platform chart source | ✅ PASS |
| Major chart bugs | ✅ Mostly resolved |
| Stage 2 runtime validation | ⏳ PENDING — deferred to 2026-11-26 |
| NATURALGAS runtime verification | ❌ FAIL — `PlatformCommodityLiveEnabled=false`, `McxNaturalGasToken=0` (expected; config not set) |

**FREEZE IN EFFECT until Stage 2 result is known:**

```
NO CODE CHANGES
NO REFACTORING
NO ARCHITECTURE CHANGES
NO NEW FEATURES
```

Reason: sufficient evidence that chart problems ≠ primary blocker. Any further changes tonight introduce new variables before real runtime validation.

**First question tomorrow:** Does the Platform pipeline work live during market hours?

## Next step (not coding)

Wait for **2026-11-26 NSE cash session** → execute [`STAGE-2-ONE-PAGE-RUNBOOK.md`](./STAGE-2-ONE-PAGE-RUNBOOK.md) → T0 → ~5m → T1 → `validate-stage2-six-gates.ps1` → SignalR ×10 → sign-off → archive → `PHASE-EXECUTION-LOG`.

- **Stage 2 PASS** → open Stage 3 (`MaxSymbols=65`); repeat validation at full scale.
- **Stage 2 FAIL** → failed gate → [`STAGE-2-FAILED-GATE-DECISION-TREE.md`](./STAGE-2-FAILED-GATE-DECISION-TREE.md) → that gate only → document → **stop** (no Stage 3, no 1D.2 until understood).

## Entry points

| Role | Doc |
|------|-----|
| Next session | [`AGENT-C-NEXT-SESSION.md`](./AGENT-C-NEXT-SESSION.md) |
| Stage 2 runbook | [`STAGE-2-AGENT-C.md`](./STAGE-2-AGENT-C.md) |
| Master template (Stage 1) | [`PHASE-1D.1-SIGN-OFF-TEMPLATE.md`](./PHASE-1D.1-SIGN-OFF-TEMPLATE.md) |
| Execution log | [`../PHASE-EXECUTION-LOG.md`](../PHASE-EXECUTION-LOG.md) |