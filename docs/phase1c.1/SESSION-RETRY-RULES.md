# Phase 1C.1 — m.Stock session failure & retry rules

**Scope:** batch `scripts/backfill-phase1c-equities.ps1` only.  
**Not a code/architecture issue** — blank charts after partial backfill mean Timescale never received that symbol’s history.

---

## Failure signature

Stop the batch when you see any of:

| Signal | Meaning |
|--------|---------|
| `Equity token resolve skipped … m.Stock session missing` | Session file empty / expired |
| `Platform history backfill failed: Unknown symbol or instrument token` | Same root cause mid-job |
| `FAILED SYMBOL interval (exit 1)` in batch log | Record **SYMBOL** + **interval** as resume point |

Default halt: **first failure exits the script** (no silent skip).

---

## Do not

- **Do not** restart from `ADANIENT` — duplicates work and wastes m.Stock quota.
- **Do not** sign Phase **1C.1 PASS** while monitor shows **&lt; 60** complete equities.
- **Do not** run batch and full `start-app.ps1` backend on the same machine if DLL lock errors appear — `stop-app.ps1` first.

---

## Retry procedure (human-in-the-loop)

1. **Broker panel** → reconnect m.Stock until status **CONNECTED**.
2. Confirm session file updated: `%AppData%\TradeWithBeast\mstock-session.json` (mtime recent).
3. `.\stop-app.ps1`
4. Read resume point:
   - `docs/phase1c.1/backfill-resume-point.txt` (written on batch failure), **or**
   - `.\scripts\monitor-phase1c1-backfill.ps1 -SuggestResume`
5. Resume (example after stop at `EICHERMOT minute`):

```powershell
.\scripts\backfill-phase1c-equities.ps1 -SkipPilot -FromSymbol EICHERMOT
```

6. **Same symbol may re-run** if it failed on `minute` — that is correct; completed intervals are idempotent upserts.

---

## Optional automated wait-retry (same job)

Use only when you can refresh login **without** leaving the terminal:

```powershell
.\scripts\backfill-phase1c-equities.ps1 -SkipPilot -FromSymbol EICHERMOT `
  -MaxSessionRetries 3 -SessionRetryWaitSec 180
```

| Parameter | Default | Rule |
|-----------|---------|------|
| `MaxSessionRetries` | `0` | `0` = exit immediately (recommended for unattended runs) |
| `SessionRetryWaitSec` | `120` | Wait between retries; refresh m.Stock during wait |

Each retry re-attempts the **same** symbol+interval. If all retries fail, behavior matches default: write resume file and **exit 1**.

---

## Progress while running

```powershell
.\scripts\monitor-phase1c1-backfill.ps1              # one-shot
.\scripts\monitor-phase1c1-backfill.ps1 -Watch        # refresh every 60s
.\scripts\monitor-phase1c1-backfill.ps1 -Watch -IntervalSec 120
```

Target before API verify: **65 / 65** complete (3 intervals each), or **≥ 60** if one symbol is a known data/token exception.

---

## After batch completes

```powershell
.\start-app.ps1
.\scripts\verify-phase1c1-charts.ps1 -SqlCheck
```

See `PHASE-1C.1-PASS-CHECKLIST.md` for PASS gates and manual 9-symbol UI sample.