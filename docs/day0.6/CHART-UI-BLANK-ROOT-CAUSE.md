# UI blank chart — root cause (Post Phase 0.6)

**Symptom:** `GET /api/board/chart/NIFTY?interval=5minute&depth=full` returns `chartSource: Dhan`, `candles: []`, while Redis has `chart:NIFTY:5minute:full` and worker metrics increase.

---

## Exact code path (Legacy — broken UI)

```text
BoardController.GetChart
  → IChartHistoryProvider (_chartHistory)
  → ChartDataPlaneChartHistoryProvider.Active
       when ChartOptions.IsPlatformDataPlane == false
  → LegacyCompositeChartHistoryProvider.GetChartAsync
  → MockMarketService.ChartAsync
  → Dhan / broker history
  → chartSource = Dhan, candles often [] when history unavailable
```

**Board snapshot** (`GET /api/board`) is unrelated — it uses `MockMarketService.Snapshot()` only, not `IChartHistoryProvider`.

---

## Exact code path (Platform — expected)

```text
ChartDataPlaneChartHistoryProvider.Active
       when ChartOptions.IsPlatformDataPlane == true
  → RedisTimescaleChartHistoryProvider.GetChartAsync
  → RedisChartSeriesCache.TryGetAsync → hit
  → ChartSource.Platform, candles populated
```

---

## Root cause

**Configuration split-brain**, not a missing provider registration:

| Setting | appsettings / start-app (before fix) | Worker window (manual env) |
|---------|--------------------------------------|----------------------------|
| `Chart:DataPlane` | **Legacy** | often **Platform** |
| `Chart:PlatformWorkerEnabled` | false in json | **true** via env |

`IChartHistoryProvider` is correctly registered as `ChartDataPlaneChartHistoryProvider` (`Program.cs`). Platform provider is registered and wired. Selection is **only** `_options.IsPlatformDataPlane` (`ChartDataPlaneChartHistoryProvider.cs` lines 27–28).

`start-app.ps1` restarted the API with **Development** profile but **no** `Chart__DataPlane=Platform`, so the UI hit **Legacy** while a prior/manual process could still feed Redis.

---

## Minimal fix (applied)

1. **`appsettings.Development.json`** — `DataPlane: Platform`, worker enabled + demo ticks for local/docker.
2. **`start-app.ps1`** — sets `Chart__DataPlane`, worker env vars; runs `platform-infra.ps1`.
3. **`Program.cs`** — startup log + **warning** when worker enabled but DataPlane is Legacy.
4. **`board.models.ts`** — add `Platform` to `ChartSource` type (JSON contract).

Production default **`appsettings.json`** remains `DataPlane: Legacy` for rollback.

---

## Verification steps

```powershell
.\scripts\platform-infra.ps1
.\start-app.ps1
```

```powershell
# Expect Platform + bars
$r = Invoke-RestMethod 'http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full'
$r.chartSource   # Platform
$r.candles.Count  # > 0
```

```powershell
curl.exe -s -D - 'http://127.0.0.1:45211/api/board/chart/NIFTY?interval=5minute&depth=full&nocache=1' -o NUL | findstr /i X-Chart
```

UI: open http://127.0.0.1:45212 — NIFTY chart should paint; console `[CHART-1] resolved candleCount > 0`.

---

## Follow-up: API OK but UI still blank (sanitize)

**Symptom:** API returns `chartSource: Platform`, `candles.length > 0`, console `[INTRADAY-BAR-REJECT] Dropped N bar(s)` and `sanitize emptied ALL bars`.

**Cause:** `sanitizeChartCandles` always called `filterIntradayToAllowedSession`, which uses `lastTradedSessionDateKey()` (e.g. Friday on a weekend). Demo/worker bars stamped with **today** (Sunday) fail `bar.dateKey > lastTraded`.

**Fix:** `platformFaithful` sanitize path (`chart-ui.util.ts`, `app.component.ts`, `chart-persistence.service.ts`) — normalize + interval align only; no last-traded calendar cap.

**Rollback:** `Chart__DataPlane=Legacy` or revert Development json.

---

## Answers to investigation checklist

1. **Why chartSource=Dhan?** Legacy provider → `MockMarketService` Dhan path.
2. **Is DataPlane respected?** Yes — `ChartDataPlaneChartHistoryProvider` only.
3. **UI bypass Redis?** No — UI calls same `/api/board/chart`; server plane was Legacy.
4. **Platform registered but not selected?** Registered; not selected when `DataPlane != Platform`.
5. **Board vs chart logic?** Different services (`Snapshot` vs `IChartHistoryProvider`).