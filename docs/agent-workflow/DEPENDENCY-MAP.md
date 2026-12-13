# Dependency map

## Phase gates (application)

| Gate | Condition |
|------|-----------|
| Stage 3 (65 symbols) | `P1-VAL-002` = APPROVED |
| P3 (1D.2 SignalR UI) | `P1-VAL-002` = APPROVED |
| P2-PERF-* bulk work | `P1-VAL-002` = APPROVED recommended |
| P5 Stage 3 validation | `P2-PERF-001` + `P1-VAL-002` |

## Task dependencies

| Task ID | Blocked by | Blocks |
|---------|------------|--------|
| P0-SEC-001 | — | safe git hygiene credibly |
| P0-SEC-002 | — | P0-SEC-003, credible Stage 2 evidence |
| P0-SEC-003 | P0-SEC-002 | — |
| P1-VAL-001 | App + Docker (+ Dhan via secrets) | P1-VAL-002 |
| P1-VAL-002 | P1-VAL-001 PASS | Stage 3, P3, P2-PERF default |
| P1-DIAG-001 | P1-VAL-001 | — |
| P2-PERF-001 | P1-VAL-002 | P5-OPS-001 |
| P3-UI-* | P1-VAL-002 | — |
| P5-OPS-001 | P2-PERF-001, P1-VAL-002 | — |

## Stage 2 six gates (measurement)

1. SQL 1A / 1B  
2. API  
3. Redis  
4. SignalR  
5. Metrics: `market_ticks_total > 0`, `worker_candle_builds_total > 0`, `market_feed_freshness < 5s`

Do not treat demo-metric issues as resolved without runtime evidence (`P1-DIAG-001`).