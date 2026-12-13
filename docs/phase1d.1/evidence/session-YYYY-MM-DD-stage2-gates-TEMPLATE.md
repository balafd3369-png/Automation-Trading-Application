# Phase 1D.1 Stage 2 — gate evidence (YYYY-MM-DD)

**Config:** `PlatformEquityLiveMaxSymbols=10`  
**Collector:** Agent C — `collect-phase1d1-gates.ps1 -Stage 2`

## Metrics (T1)

- `market_ticks_total` =
- `worker_candle_builds_total` =
- `market_feed_freshness_seconds` =

## SQL 1A — T0 vs T1

Paste both snapshots; confirm **30 rows** each and bucket advance.

## SQL 1B

Confirm **30** tails, `source = mstock-worker`.

## API (5minute fast)

Paste T0/T1 table for all 10 symbols.

## Redis payloadSha16

| Symbol | T0 | T1 |
|--------|----|----|
| (10 rows) | | |

## SignalR `messages` (45s each)

| Symbol | messages |
|--------|----------|
| (10 rows) | |

## Verdict

**Stage 2:** ☐ PASS ☐ FAIL