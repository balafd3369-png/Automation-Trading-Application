# Metrics catalog — Day 1 inventory

**Rule:** Inventory only — **do not implement** missing series until Day 3+ unless noted.

---

## Prometheus `/metrics` (API)

| Metric | Status | Location | Notes |
|--------|--------|----------|-------|
| `chart_load_ms` (histogram) | **Stub** (zeros) | `ChartPlatformMetrics.cs`, `GET /metrics` | Wire from `GetChart` Day 3 |
| `redis_hit_rate` | **Missing** (stub 0) | same | Day 3 Platform path |
| `signalr_connections` | **Missing** (stub 0) | same | Day 4+ |
| `ws_reconnects_total` | **Missing** (stub 0) | same | Worker Day 4 |
| `candle_build_time_ms` | **Missing** (stub 0) | same | Worker Day 4 |

---

## Structured logs (Day 1 — available)

| Event / field | Status | Source |
|---------------|--------|--------|
| `ChartHttpAudit` | **Available** | `ChartRequestAudit.LogGetChart` |
| `RequestId` | **Available** | `X-Correlation-Id` / trace id |
| `Provider` | **Available** | `ChartSource` enum on response |
| `DurationMs`, `Bars` | **Available** | per request |

---

## Existing service diagnostics

| Component | Status | File |
|-----------|--------|------|
| Chart pipeline debug | Available (ops) | `ChartCandleDiagnostics`, `ChartDebugController` |
| Dhan parity | Available | `ChartDhanParity.cs` |
| System health / broker probes | Available | `SystemHealthMonitoring*` |

---

## Needed for Day 3+ (not implemented Day 1)

| Metric | Phase | Purpose |
|--------|-------|---------|
| `cache_hit_ratio` / `redis_hit_rate` live | Day 3 | SLO hot path |
| `chart_data_age_sec` | Day 3 | Header + gauge |
| `chart_source` label | Day 3 | redis / timescale / legacy |
| Worker heartbeat | Day 4 | Freshness SLO |
| SignalR push batch latency | Day 4 | Live delay |

---

## Classification summary

| Category | Available | Missing |
|----------|-----------|---------|
| Chart HTTP duration | Log only | Prometheus histogram live |
| Cache | — | Redis/Timescale hit rate |
| Live | Partial (health) | SignalR / WS counters |
| Worker | — | All worker metrics |