# Agent C — Day 3 verification checklist

**Gate:** Day 4 blocked until **PASS** signed in `docs/PHASE-EXECUTION-LOG.md`.

---

## 1. Build & health

```powershell
.\stop-app.ps1
cd backend
dotnet build
dotnet run
```

```powershell
curl.exe -s http://127.0.0.1:45211/metrics
```

- [ ] HTTP **200**
- [ ] Metrics present: `redis_hit_rate`, `redis_chart_hits_total`, `redis_chart_misses_total`  
  _(Checklist alias: hit/miss totals — not `redis_hit_total` / `redis_miss_total`.)_

---

## 2. Legacy regression (`Chart:DataPlane` = `Legacy`)

Compare **NIFTY / BANKNIFTY / FINNIFTY** 5m to `docs/baseline/Golden-Candles/`.

- [ ] Payload unchanged (Day 2 behavior)
- [ ] `ChartHttpAudit` in logs
- [ ] `X-Correlation-Id` on cache-busting request
- [ ] No `PlatformChart RedisHit` on Legacy path

---

## 3. Platform infrastructure

**Requires Docker Desktop** (or reachable Redis + Timescale).

```powershell
.\scripts\platform-infra.ps1
.\scripts\seed-platform-charts.ps1
```

- [ ] `127.0.0.1:6379` open
- [ ] `127.0.0.1:5433` open
- [ ] Seed reports row count

Install (if missing):

```powershell
winget install Docker.DockerDesktop
# Restart machine; enable WSL2 if prompted; docker compose version
```

---

## 4. Platform path (`Chart:DataPlane` = `Platform`)

Restart API with Platform config (`appsettings.Development.json` or `Chart__DataPlane=Platform`).

**First request** (cache bust `&nocache=1`):

```powershell
curl.exe -s -D - "http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full&nocache=1" -o NUL | findstr /i "X-Chart"
```

- [ ] Log: `PlatformChart RedisMiss` + `PlatformChart TimescaleRead`
- [ ] Header: `X-Chart-Source: timescale`

**Second request** (same URL):

- [ ] Log: `PlatformChart RedisHit`
- [ ] Header: `X-Chart-Source: redis`
- [ ] `/metrics`: `redis_chart_hits_total` increased

---

## 5. No Dhan on Platform

- [ ] No Dhan chart HTTP for Platform `GetChart` (grep logs during Platform test)

---

## 6. Rollback

```powershell
$env:Chart__DataPlane = "Legacy"
# restart API
```

- [ ] Golden payloads restored
- [ ] `X-Chart-Source: legacy` (when bars present) or Legacy Dhan empty snapshot

---

## Sign-off block (append to `PHASE-EXECUTION-LOG.md` on PASS)

```text
PHASE: DAY 3 PLATFORM DATA PLANE
Build Status: PASS
Verification: Legacy unchanged; Timescale read; Redis hit; Rollback; Metrics
Decision: PASS -> Open Day 4
```

**Current blocker (2025-11-22):** Docker not installed — see interim log in `PHASE-EXECUTION-LOG.md`.