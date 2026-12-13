# Stage 2 — failed-gate decision tree (full)

**Policy:** Investigate **the failing gate only**. No scope expansion.  
**Frozen unless tree proves otherwise:** MaxSymbols=65, 1D.2, ChartHub, parser, new features.

Copy of the compact tree lives in [`STAGE-2-ONE-PAGE-RUNBOOK.md`](./STAGE-2-ONE-PAGE-RUNBOOK.md) §4.

## SQL 1A

| Symptom | First checks | Allowed next step |
|---------|--------------|-------------------|
| `< 30` rows | Cash window? All 10 in `Phase1bPilotSymbols`? | Re-run T0 after 2 min; per-missing symbol API + subscribe log |
| `latest_bucket` not today | UTC vs IST date in DB; market open | Same symbol SQL + worker live set |
| No T0→T1 advance | OTP; `market_ticks_total`; 5 min wait | `grep-worker-log.ps1` ingest line only |

## SQL 1B

| Symptom | First checks | Allowed next step |
|---------|--------------|-------------------|
| `source` not `mstock-worker` | One symbol or all? | Per-symbol tail history; worker ingest for that token |
| `close` flat | Illiquid minute vs 5m | Compare API T1; extend wait 5m (measurement, not code) |

## API

| Symptom | First checks | Allowed next step |
|---------|--------------|-------------------|
| `chartSource` ≠ Platform | `Chart__DataPlane` | Env fix + **new session** (not mid-T0/T1) |
| Tail not today | SQL 1A for symbol | Redis + worker for symbol only |

## Redis

| Symptom | First checks | Allowed next step |
|---------|--------------|-------------------|
| Key missing | `redis_preload_refresh_total` | Worker pipeline for symbol |
| `payloadSha16` unchanged | T0/T1 during cash | Ticks for symbol; `notLive` / `unknownToken` in log |
| One symbol stuck | Others changed? | Isolate symbol token mapping |

## SignalR

| Symptom | First checks | Allowed next step |
|---------|--------------|-------------------|
| `messages = 0` | Hub 200; `-BaseUrl` correct; 45s in session | SQL/Redis moving for symbol |
| All 10 zero | Metrics healthy? | Hub + worker emit path; **not** Angular |

## Metrics

| Symptom | First checks | Allowed next step |
|---------|--------------|-------------------|
| `market_feed_freshness` high | Broker connected? | Session/WS gate only |
| `ws_reconnects` storm | Tee log first frame | LOGIN/subscribe gate; not parser unless `ticksParsed=0` |
| Ticks OK, builds flat | `worker_candle_builds_total` | PlatformCandlePipeline for live set only |

## Outcomes

- **Transient / market closed:** FAIL session note; reschedule — not Stage 2 PASS.
- **Single-symbol gap:** Document symbol in sign-off FAIL; optional targeted fix **one gate** in follow-up session.
- **All gates PASS:** Archive evidence; do not merge engineering work into this session.