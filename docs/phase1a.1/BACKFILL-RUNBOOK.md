# Platform historical backfill — runbook (Phase 1A.1 Task 1)

**Scope:** NSE indices × **`minute` / `5minute` / `15minute`** × **30 calendar days** — m.Stock primary ingest.

Chunk sizes (m.Stock **1000 candle** cap): `minute` = 1 day, `5minute` = 8 days, `15minute` = 20 days per request.

## Prerequisites

- Docker: Redis `6379`, Timescale `5433` (`.\scripts\platform-infra.ps1`)
- **m.Stock access token** (required — API key / password alone are not enough):
  - **Option A:** Log in via app Broker panel (OTP). Token is saved to  
    `%AppData%\TradeWithBeast\mstock-session.json`
  - **Option B:** User secret `MStock:AccessToken` (Development)
  - **Option C:** `$env:MStock__AccessToken = '…'` for this shell only
- Script sets `ASPNETCORE_ENVIRONMENT=Development` so user secrets and `.env` load
- `Chart:TimescaleConnection` + `Chart:RedisConnection` (script sets defaults)

**Failure:** `m.Stock session missing` → complete Option A/B/C above, then re-run.

### Dhan-only UI hides OTP

If the Broker menu only shows Dhan text (no **Request OTP**), disable Dhan-only mode:

```powershell
cd backend
dotnet user-secrets set "Dhan:ReplaceMStockBroker" "false"
cd ..
.\stop-app.ps1
.\start-app.ps1
```

Hard refresh (Ctrl+F5). `GET /api/broker/capabilities` should show `dhanOnly: false`, `mstockOtp: true`. Complete m.Stock OTP, then run backfill.

## Run

```powershell
.\scripts\backfill-platform-history.ps1 -Symbol NIFTY -Interval 5minute -Days 30
```

Manual:

```powershell
cd backend
$env:Chart__TimescaleConnection = "Host=127.0.0.1;Port=5433;Database=charts;Username=platform;Password=platform"
$env:Chart__RedisConnection = "127.0.0.1:6379"
dotnet run --no-launch-profile -- --backfill-platform-history --symbol NIFTY --interval 5minute --days 30
```

**Flags:** `--keep-synthetic` skips deleting `seed` / `demo-worker` rows before Redis warm (default clears them for NIFTY 5m).

## Verify Timescale

```sql
SELECT source, COUNT(*)
FROM candles
WHERE symbol = 'NIFTY' AND interval = '5minute'
GROUP BY source
ORDER BY 2 DESC;
```

Expect **`mstock-historical`** dominant after successful run.

## Verify API (API running on 45211)

```powershell
Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full' |
  Select-Object name, chartSource, @{n='bars';e={$_.candles.Count}}, @{n='last';e={$_.candles[-1].close}}
```

Expect `chartSource` = **Platform**, OHLC in live NIFTY range (not flat ~25000 demo).

## Source values

| Source | Meaning |
|--------|---------|
| `mstock-historical` | This backfill job |
| `mstock-worker` | Live WS aggregation (session) |
| `dhan-historical` | Phase 1A.1 fallback (not Task 1) |
| `seed` / `demo-worker` | Dev synthetic — cleared by default on backfill |