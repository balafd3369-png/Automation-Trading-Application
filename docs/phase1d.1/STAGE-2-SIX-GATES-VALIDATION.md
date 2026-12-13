# Stage 2 — six-gate validation (PASS bar only)

Use after **T0** and **T1** (`collect-phase1d1-gates.ps1 -Stage 2`).  
Automated helper: `..\..\scripts\validate-stage2-six-gates.ps1 -T0Path ... -T1Path ...`

## Gate 1 · SQL 1A

| Check | PASS |
|-------|------|
| Row count in T0 output | `(30 rows)` |
| Row count in T1 output | `(30 rows)` |
| Each symbol × interval | minute, 5minute, 15minute for all 10 pilots |
| T0 → T1 | `latest_bucket` and/or `bars_today` increases (cash session) |

**FAIL triage:** [STAGE-2-FAILED-GATE-DECISION-TREE.md](./STAGE-2-FAILED-GATE-DECISION-TREE.md) → SQL 1A

## Gate 2 · SQL 1B

| Check | PASS |
|-------|------|
| Row count | `(30 rows)` |
| Every `source` column | `mstock-worker` |
| T0 → T1 | `close` moves on minute / 5m for liquid names |

## Gate 3 · API

| Check | PASS |
|-------|------|
| All 10 rows in T0/T1 API table | `chartSource = Platform` |
| `tailUtc` | calendar **today** (UTC date in output) |
| T1 vs T0 | `close` or tail time advances where market active |

## Gate 4 · Redis

| Check | PASS |
|-------|------|
| All 10 keys | present; TTL > 0 (not `missing`) |
| T0 vs T1 | `payloadSha16` **different** per symbol (active session) |

## Gate 5 · SignalR

| Check | PASS |
|-------|------|
| Each pilot (45s, 5m) | JSON `messages` **> 0** |
| Hub | `connected` = 1, `failureRate` = 0 |

## Gate 6 · Metrics

| Check | PASS |
|-------|------|
| T1 vs T0 | `market_ticks_total` **higher** |
| T1 vs T0 | `worker_candle_builds_total` **higher** |
| T1 | `market_feed_freshness_seconds` **low** (≪ 60 during session) |
| | `ws_reconnects_total` stable (no storm) |

## Stage 2 sign-off

All six **PASS** → [STAGE-2-SIGN-OFF-CHECKLIST.md](./STAGE-2-SIGN-OFF-CHECKLIST.md) → [evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md](./evidence/STAGE-2-SIGN-OFF-EVIDENCE-TEMPLATE.md) → [PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md](./PHASE-1D.1-STAGE-2-SIGN-OFF-TEMPLATE.md).  
Any **FAIL** → decision tree for **that gate only** → document → stop.