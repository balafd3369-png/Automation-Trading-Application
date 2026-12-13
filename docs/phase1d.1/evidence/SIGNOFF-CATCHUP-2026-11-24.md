# Market open signoff — catch-up · 2026-11-24

**Status @ ~11:18 IST:** Morning checkpoints **not recorded**. API **down**. Docker **down**.

Label all runs today as **late capture** (after 09:45). Still valid for **GO/NO-GO** if broker session + Platform data are healthy.

---

## Prerequisites (in order)

1. **Start Docker Desktop** → then:

   ```powershell
   cd Automation-Trading-Application
   docker compose -f docker-compose.platform.yml up -d
   ```

2. **Start backend** (Stage 2 env):

   ```powershell
   cd Automation-Trading-Application
   $env:Chart__DataPlane = 'Platform'
   $env:Chart__PlatformWorkerEnabled = 'true'
   $env:Chart__PlatformEquityLiveEnabled = 'true'
   $env:Chart__PlatformEquityLiveMaxSymbols = '10'
   $env:Chart__PlatformWorkerDemoTicks = 'false'
   .\scripts\start-backend-tee-session.ps1
   ```

   *(Separate terminal for frontend if needed: `cd frontend; npm start`.)*

3. **m.Stock OTP** on UI → verify:

   ```powershell
   Invoke-RestMethod http://127.0.0.1:45211/api/broker/session
   ```

4. Wait **~1–2 min** after OTP during market hours.

---

## Catch-up verification (live session)

Use **today’s** completeness:

```powershell
cd Automation-Trading-Application
.\scripts\verify-market-open.ps1 -Checkpoint "0920-late-capture" -TodaySession
.\scripts\verify-market-open.ps1 -Checkpoint "0930-late-capture" -TodaySession
.\scripts\verify-market-open.ps1 -Checkpoint "0945-late-capture" -TodaySession
```

Or single run:

```powershell
.\scripts\verify-market-open.ps1 -Checkpoint "1118-catchup" -TodaySession
```

```powershell
.\scripts\verify-board-zones.ps1
```

---

## Signoff (NIFTY + BANKNIFTY only)

| Gate | Required |
|------|----------|
| Chart | PASS |
| Zones | PASS |
| Completeness | PASS |
| Parity | PASS |

Read: `docs/phase1d.1/MARKET-OPEN-SIGNOFF.md`

**GO** → Platform roadmap / optional Phase 1A.2 SENSEX later.  
**NO-GO** → triage only; no SENSEX; no Redis expansion.

Evidence paths:

- `docs/phase1d.1/evidence/market-open-*.json`
- `docs/verification/20261124-open.md`