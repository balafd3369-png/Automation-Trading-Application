# Agent C — Day 4 verification checklist

**Gate:** Phase 0.6 blocked until **PASS** in `docs/PHASE-EXECUTION-LOG.md`.  
**Scope:** `docs/phases/DAY-4-AGENT-A-BRIEF.md`

---

## 1. Infra

```powershell
.\scripts\platform-infra.ps1
```

- [ ] Redis 6379
- [ ] Timescale 5433

## 2. Build & API

```powershell
.\stop-app.ps1
cd backend
dotnet build
dotnet run
```

- [ ] `/metrics` 200

## 3. Worker

- [ ] Start `MarketDataWorker` (per `WORKER-AND-SIGNALR.md`)
- [ ] `market_ticks_total` increases (or documented closed-market test hook)

## 4. Timescale

- [ ] Candle row count grows for seeded symbols/intervals

## 5. Redis preload

- [ ] `docker exec … redis-cli KEYS "chart:*"` non-empty
- [ ] Keys match `chart:NIFTY:5minute:full` pattern (Day 3 format)

## 6. Platform chart

- [ ] `Chart:DataPlane=Platform`
- [ ] GET chart with cache-bust query → Redis hit path (see Day 3 OutputCache note)

## 7. SignalR

- [ ] Test client connected
- [ ] `signalr_connections > 0`
- [ ] Receive candle update event

## 8. Rollback

- [ ] `Chart__DataPlane=Legacy` → Legacy golden behavior

## Sign-off

Copy block from `DAY-4-AGENT-A-BRIEF.md` into `PHASE-EXECUTION-LOG.md`.