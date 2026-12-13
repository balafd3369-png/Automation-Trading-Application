# Windows Task Scheduler — daily verification (manual setup)

**Do not auto-enable.** Create tasks only after API path, working directory, and account are confirmed.

---

## Paths

| Item | Example |
|------|---------|
| Working directory | `C:\...\Automation-Trading-Application` |
| PowerShell | `powershell.exe` |
| Open script | `.\scripts\verify-market-open.ps1` |
| Close script | `.\scripts\verify-market-close.ps1` |

Use **Run whether user is logged on or not** only if the API runs as a service under the same account.

---

## Open verification (IST)

Create **four** tasks (one per checkpoint). Time zone: **(UTC+05:30) Chennai, Kolkata, Mumbai, New Delhi** or set local clock to IST.

| Task name | Time IST | Arguments |
|-----------|----------|-----------|
| `TWB-Verify-MarketOpen-0920` | 09:20 | `-NoProfile -ExecutionPolicy Bypass -File ".\scripts\verify-market-open.ps1" -Checkpoint 0920` |
| `TWB-Verify-MarketOpen-0930` | 09:30 | `... -Checkpoint 0930` |
| `TWB-Verify-MarketOpen-0945` | 09:45 | `... -Checkpoint 0945` |

**Trigger:** Daily, weekdays only (Mon–Fri). Adjust for NSE holidays manually or add holiday calendar later.

**Action:**

```text
Program: powershell.exe
Arguments: -NoProfile -ExecutionPolicy Bypass -File "FULL_PATH\Automation-Trading-Application\scripts\verify-market-open.ps1" -Checkpoint 0920
Start in: FULL_PATH\Automation-Trading-Application
```

**On failure:** Event Viewer or custom action if `%ERRORLEVEL%` is `2` (FAIL) or `1` (WARN).

---

## Close verification (IST)

| Task name | Time IST | Arguments |
|-----------|----------|-----------|
| `TWB-Verify-MarketClose-1535` | 15:35 | `-Checkpoint 1535` |
| `TWB-Verify-MarketClose-1545` | 15:45 | `-Checkpoint 1545` |

Same **Start in** and PowerShell invocation as open tasks.

---

## Optional: log task exit code

Add to task **Add arguments**:

```text
; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
```

Or wrap in a small batch:

```batch
@echo off
cd /d "FULL_PATH\Automation-Trading-Application"
powershell -NoProfile -ExecutionPolicy Bypass -File ".\scripts\verify-market-open.ps1" -Checkpoint 0920
exit /b %ERRORLEVEL%
```

---

## Outputs to monitor

| Kind | Location |
|------|----------|
| Markdown | `docs\verification\YYYYMMDD-open.md` / `-close.md` |
| JSON | `docs\phase1d.1\evidence\market-open-0920.json` |
| Signoff | `docs\phase1d.1\MARKET-OPEN-SIGNOFF.md` |

---

## Exit codes (alerts)

| Code | Meaning |
|------|---------|
| 0 | PASS |
| 1 | WARN |
| 2 | FAIL — triage before Platform rollout |

---

## Prerequisites task (optional, manual)

Run **before** 09:20 if worker was down:

- Start API + worker + Docker (Redis/Timescale)
- m.Stock OTP login
- Not scheduled by default (`scripts/backfill-closed-session-5m.ps1` is operator-driven)