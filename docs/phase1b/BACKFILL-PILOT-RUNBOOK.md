# Phase 1B pilot backfill — runbook

**Symbols:** `IndexUniverse.Phase1bPilotSymbols` (10 names)  
**Intervals:** `minute`, `5minute`, `15minute`  
**Days:** 30 (default)

## Prerequisites

- Same as `docs/phase1a.1/BACKFILL-RUNBOOK.md` (Docker, m.Stock session)
- **Stop API** if `dotnet run` fails with DLL lock: `.\stop-app.ps1`

## Equity tokens

Backfill resolves **NSE EQ** tokens at runtime:

1. Cache hit: `IndexUniverse.TryGetEquityInstrumentToken`
2. Else: m.Stock OHLC quote `NSE:{SYMBOL}-EQ` → `instrument_token` (see `NseEquityInstrumentTokenResolver`)

Resolved tokens persist in-process for the backfill run and register for WS routing.

Document stable tokens after first successful run in `PILOT-EQ-TOKENS.md` (optional).

## Run

```powershell
.\scripts\backfill-phase1b-pilot.ps1
```

Single symbol:

```powershell
.\scripts\backfill-platform-history.ps1 -Symbol RELIANCE -Interval 5minute -Days 30
```

## Verify Timescale

```sql
SELECT symbol, interval, source, COUNT(*)
FROM candles
WHERE symbol = 'RELIANCE' AND interval IN ('minute','5minute','15minute')
GROUP BY symbol, interval, source;
```

Expect `mstock-historical` only.

## Verify Redis

```powershell
docker exec automation-trading-application-redis-1 redis-cli KEYS "chart:RELIANCE:*"
```