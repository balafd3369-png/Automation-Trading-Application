# Phase 1C.1 — full board equity Platform backfill

**Symbols:** `IndexUniverse.Equities` (65)  
**Intervals:** `minute`, `5minute`, `15minute`  
**Days:** 30

## Prerequisites

- Docker: Timescale + Redis (`.\scripts\platform-infra.ps1`)
- m.Stock session: `%AppData%\TradeWithBeast\mstock-session.json` (see `docs/phase1a.1/BACKFILL-RUNBOOK.md`)
- **`.\stop-app.ps1`** before batch if backend holds DLL lock

## Run

```powershell
.\scripts\backfill-phase1c-equities.ps1
```

Skip 10 pilot symbols (already in Timescale from Phase 1B):

```powershell
.\scripts\backfill-phase1c-equities.ps1 -SkipPilot
```

**Resume after m.Stock session loss** (refresh login per `phase1a.1/BACKFILL-RUNBOOK.md`, then):

```powershell
.\stop-app.ps1
.\scripts\backfill-phase1c-equities.ps1 -SkipPilot -FromSymbol EICHERMOT
```

Use the first symbol that did **not** complete (batch exits on first failure), or read `docs/phase1c.1/backfill-resume-point.txt`.

**Monitor while running:**

```powershell
.\scripts\monitor-phase1c1-backfill.ps1 -Watch
```

**Session / retry rules:** `docs/phase1c.1/SESSION-RETRY-RULES.md`  
**PASS gates:** `docs/phase1c.1/PHASE-1C.1-PASS-CHECKLIST.md`

Single symbol smoke:

```powershell
.\scripts\backfill-platform-history.ps1 -Symbol APOLLOHOSP -Interval 5minute -Days 30
```

## Verify Timescale

```powershell
docker exec automation-trading-application-timescaledb-1 psql -U platform -d charts -c `
  "SELECT symbol, interval, COUNT(*) FROM candles WHERE symbol IN ('APOLLOHOSP','MARUTI') GROUP BY 1,2 ORDER BY 1,2;"
```

## Verify API (after `.\start-app.ps1`)

```powershell
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/APOLLOHOSP?interval=5minute&depth=full' |
  Select-Object name, chartSource, @{n='bars';e={$_.candles.Count}}, b1
```

## Expected duration

~165 backfill jobs with `-SkipPilot` (55 symbols × 3 intervals). Plan **several hours**; monitor log under `docs/phase1c.1/`.