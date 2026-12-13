# Phase 1B pilot — m.Stock NSE EQ instrument tokens

Populated after first successful quote resolve or backfill log line:

`Resolved equity instrument token {SYMBOL} -> {TOKEN}`

| Symbol | m.Stock instrument_token | Verified (UTC) | Source |
|--------|------------------------|----------------|--------|
| RELIANCE | 2885 | 2026-11-22 | m.Stock OHLC quote |
| TCS | 11536 | 2026-11-22 | m.Stock OHLC quote |
| INFY | 1594 | 2026-11-22 | m.Stock OHLC quote |
| HDFCBANK | 1333 | 2026-11-22 | m.Stock OHLC quote |
| ICICIBANK | 4963 | 2026-11-22 | m.Stock OHLC quote |
| SBIN | 3045 | 2026-11-22 | m.Stock OHLC quote |
| ITC | 1660 | 2026-11-22 | m.Stock OHLC quote |
| LT | 11483 | 2026-11-22 | m.Stock OHLC quote |
| BHARTIARTL | 10604 | 2026-11-22 | m.Stock OHLC quote |
| KOTAKBANK | 1922 | 2026-11-22 | m.Stock OHLC quote |

**Backfill log:** `docs/phase1b/pilot-backfill-20261122-215342.log` (30/30 OK, ~11 min wall clock)

Snapshot API (in-process after resolve):

```csharp
IndexUniverse.EquityInstrumentTokenSnapshot()
```