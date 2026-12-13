# Daily market verification framework

**Verification only.** No strategy, formula, routing, Redis, or Timescale changes.

Answers every trading day:

1. Are charts correct?
2. Are B2/B1/S/S1/S2 correct?
3. Are headers aligned with chart close?
4. Are Platform candles complete?
5. Which symbols failed?
6. Can Platform be trusted today?

---

## Scripts

| Script | When (IST) | Scope |
|--------|------------|-------|
| [`scripts/verify-market-open.ps1`](../../scripts/verify-market-open.ps1) | 09:20, 09:30, 09:45 | 5 indices + 6 pilot equities |
| [`scripts/verify-market-close.ps1`](../../scripts/verify-market-close.ps1) | 15:35, 15:45 | 5 indices |
| [`scripts/verify-board-zones.ps1`](../../scripts/verify-board-zones.ps1) | Called from open script | Full board formula check |
| [`scripts/lib/DailyVerification.Common.ps1`](../../scripts/lib/DailyVerification.Common.ps1) | Shared library | Verdicts, reports, SLO snapshot |

Legacy helper: [`scripts/market-open-platform-health-audit.ps1`](../../scripts/market-open-platform-health-audit.ps1) (subset; prefer `verify-market-open.ps1`).

---

## Phase 1 — Market open

```powershell
cd Automation-Trading-Application
.\scripts\verify-market-open.ps1 -Checkpoint 0920
.\scripts\verify-market-open.ps1 -Checkpoint 0930
.\scripts\verify-market-open.ps1 -Checkpoint 0945
```

**Per symbol checks:** board row · `last` / `todayOpen` · `zonesVerified` · `zoneSource` · chart load · completeness · `platformTrusted` · price parity.

**APIs:** `GET /api/board` · `GET /api/board/zone-health` · `GET /api/platform/chart-completeness/{symbol}` · `GET /api/board/chart/{symbol}`

**Outputs:**

| Output | Path |
|--------|------|
| Checkpoint JSON | `docs/phase1d.1/evidence/market-open-0920.json` (etc.) |
| Daily markdown | `docs/verification/YYYYMMDD-open.md` |
| NIFTY/BANKNIFTY signoff | `docs/phase1d.1/MARKET-OPEN-SIGNOFF.md` |

**Signoff rule:** Platform/Redis work only if **NIFTY** and **BANKNIFTY** are **PASS** on chart, completeness, zones, parity at a checkpoint.

---

## Phase 2 — Market close

```powershell
.\scripts\verify-market-close.ps1 -Checkpoint 1535
.\scripts\verify-market-close.ps1 -Checkpoint 1545
```

**Per index:** expected/actual 5m bars (target **75** full NSE cash) · completeness % · last candle close · header/board parity · `platformTrusted` · zones.

**Completeness:**

| Verdict | Rule |
|---------|------|
| PASS | ≥ 95% |
| WARN | ≥ 80% |
| FAIL | < 80% |

**Outputs:** `docs/verification/YYYYMMDD-close.md` · `docs/phase1d.1/evidence/market-close-1535.json`

---

## Phase 3 — Reports

Markdown reports include timestamp, environment, summary table, SLO snapshot, `verify-board-zones` output (open), and failure analysis table (symbol, reason, evidence, file, method, fix).

---

## Phase 4 — Exit codes

| Code | Meaning |
|------|---------|
| **0** | PASS (no FAIL; no WARN on pilot set) |
| **1** | WARN (at least one WARN; no FAIL) |
| **2** | FAIL (any symbol FAIL) |

Task Scheduler can use `%ERRORLEVEL%` for alerting.

---

## Phase 5 — SLO validation

Each run records a snapshot against [`docs/PRODUCTION-SLO.md`](../PRODUCTION-SLO.md):

- Zones verified %
- Chart completeness PASS % (pilot universe)
- Parity PASS %
- Platform trusted %

Latency SLOs (k6 `chart_load_ms`, p95 &lt; 1s) remain separate from this framework.

---

## Phase 6 — Failure analysis

Failures include mapped **file/method** hints (read-only triage):

| Reason | Primary code path |
|--------|-------------------|
| `today-open-off-scale` | `ZoneOhlcConsistency.Verify` |
| `completeness-fail` | `PlatformChartCompletenessService` |
| `parity-fail` | Board snapshot vs chart tail / UI `displayLast` |
| `zones-not-verified` | `MockMarketService.ApplyHistory` |

Full catalog: `scripts/lib/DailyVerification.Common.ps1` → `$FailureCatalog`.

**Policy:** FAILED gate → [`STAGE-2-FAILED-GATE-DECISION-TREE.md`](../phase1d.1/STAGE-2-FAILED-GATE-DECISION-TREE.md) — fix only verified blockers.

---

## Phase 7 — Scheduling

See [`WINDOWS-TASK-SCHEDULER.md`](./WINDOWS-TASK-SCHEDULER.md). **Do not enable automatically** until operators review paths and API port.

---

## Preconditions

1. API listening (default `http://127.0.0.1:45211`).
2. m.Stock OTP / broker session for live open.
3. Post-close: optional `scripts/backfill-closed-session-5m.ps1` before close verification.

---

## Related

- [`MARKET-OPEN-PLATFORM-HEALTH-AUDIT.md`](../phase1d.1/MARKET-OPEN-PLATFORM-HEALTH-AUDIT.md)
- [`CHART-COMPLETENESS-GATE.md`](../phase1d.1/CHART-COMPLETENESS-GATE.md)
- [`STAGE-2-OPERATOR-INDEX.md`](../phase1d.1/STAGE-2-OPERATOR-INDEX.md)