# Validation: P3-UI-HISTORICAL-ZONES-001

- **verdict:** PASS
- **validated_at:** 2026-12-15
- **scope:** Latest uncommitted diff only
- **workflow_metadata:** `P3-UI-HISTORICAL-ZONES-001` remains absent from `TASK-REGISTER.json`. This metadata limitation does not block independent technical validation. Validation did not modify the register.

## Criteria matrix

| Criterion | Result | Evidence |
|---|---|---|
| Read only from platform-owned Timescale candles; no broker, synthetic/bundled OHLC, localStorage authority, write, or backfill side effect | PASS | `BoardController.GetHistoricalZones` calls only `ICandleStore.ReadSessionOhlcAsync`; `TimescaleCandleStore` performs a parameterized `SELECT` from `candles`; the Angular client calls only `/api/board/historical-zones/...`. No broker, client-storage, write, or backfill path is introduced. |
| Return zones only for the selected date plus two prior demonstrably complete NSE cash sessions | PASS | The store returns the latest three complete stored sessions through the selected date in ascending order. `HistoricalZoneCalculator.Build` requires at least three sessions and requires the last session date to equal the selected date. Formula, missing-selected-date, invalid-OHLC, and explicit fewer-than-three tests pass. |
| Restrict aggregation to 09:15–15:30 IST with one explicit supported interval | PASS | SQL fixes `interval = 'minute'`, filters 09:15 inclusive through 15:30 exclusive IST, and requires 375 distinct minute buckets. The integration test proves an inserted `5minute` row cannot influence OHLC. |
| Reject a currently forming/partial session | PASS | Partial sessions cannot satisfy the 375-distinct-minute predicate. Integration coverage inserts a 100-minute selected session and proves exclusion; controller coverage exercises the current-forming-session rejection branch. |
| Reuse `ZoneOhlcConsistency` validation and inputs | PASS | `HistoricalZoneCalculator.Build` uses `ZoneOhlcConsistency.BuildFromSessions` and `Verify` before formula output. |
| Keep controller orchestration thin and completeness policy behind the market-data/domain boundary | PASS | The controller validates date/symbol, requests three sessions, delegates calculation, and maps unavailable history to 404. Session completeness remains in `TimescaleCandleStore`; formula policy remains in `HistoricalZoneCalculator`. |
| Put historical zone visibility and date viewport behavior in a focused chart policy pipeline | PASS | `chart-historical-zone.pipeline.ts` owns historical/live level selection, stale-response identity policy, and selected-session logical range. `AppComponent` uses those pure policies. |
| Preserve live restoration, symbol race protection, option exclusion, and API-only access | PASS | Focused pipeline tests cover live restoration, pure stale date/symbol suppression, selected-date absence, and zone-free option-style charts. `AppComponent` applies the tested stale-response policy and skips option loads. The service test proves reserved-symbol URL encoding (`M&M` → `M%26M`) and date query handling. |

## Cancellation propagation

- **Implementation:** PASS. `ReadSessionOhlcAsync` catches only exceptions that are not `OperationCanceledException`; cancellation from open, execute, or reader iteration propagates. The controller does not catch cancellation.
- **Focused regression:** PASS. `Historical_session_read_propagates_cancellation` directly exercises `TimescaleCandleStore.ReadSessionOhlcAsync` with a canceled token and fails if cancellation is swallowed.

## Test evidence

- PASS — focused backend rerun: 10 passed, 0 failed, 0 skipped.
  - `HistoricalZoneCalculatorTests`
  - `BoardHistoricalZonesControllerTests`
  - `Historical_sessions_require_all_375_cash_minutes_and_ignore_outside_rows`
  - `Historical_session_read_propagates_cancellation`
- PASS — focused Angular rerun: 14 passed, 0 failed.
  - `board.service.spec.ts`
  - `chart-historical-zone.pipeline.spec.ts`
- PASS — scoped IDE diagnostics: no linter errors.
- PASS — `git diff --check`.
- PASS — prior Angular production build evidence. Existing `app.component.scss` budget warning (185.42 kB against 128.00 kB) remains non-blocking.
- Non-blocking pre-existing backend compile warnings were emitted for `StockB1RejectionStrategy.cs` and `PaperAgentApiTests.cs`; focused tests still passed.

## Architecture compliance

The implementation remains aligned with the locked data plane: TimescaleDB is the durable candle authority, the API is the sole client gateway, and no Dhan/m.Stock provider mixing was introduced. Completeness stays behind the candle-store boundary, formula validation reuses the established domain policy, and chart behavior is delegated to a focused policy module.

The current architecture approval document still records `decision: REJECTED` and `final_signoff: NOT_GRANTED`; this PASS report supplies the requested validation evidence for architecture-agent re-review and does not itself grant final approval.

## Security

- SQL is parameterized; symbol, date, and bounded session count are parameters.
- Symbol lookup is constrained by `EquitySymbolCatalog`.
- Session count is clamped to 1–30 in the store and fixed to 3 by the endpoint.
- No credentials, secrets, deployment, live-order, or live-trading changes are present.
- The route follows the existing `BoardController` access policy.

## Gaps

- No remaining technical validation gap against the approved acceptance criteria and required test matrix.
- Architecture-agent final re-review is still required.
- Workflow registration remains an orchestrator decision.

## Proposed workflow outcome

- **validation_status:** PASS
- **register_change:** None by validation agent
- **next_agent:** architecture-agent for final review

