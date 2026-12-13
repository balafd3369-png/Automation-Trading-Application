# m.Stock → Dhan migration

This app can run in **Dhan-only broker mode**: prices, charts, zones, option charts, and live orders use [DhanHQ v2](https://dhanhq.co/docs/v2/). m.Stock is not registered for market data or orders when this mode is on.

## Parts

| Part | Scope | Status |
|------|--------|--------|
| **1 — Display market data** | Board LTP, indices, equity batch poll, **Dhan Data API WebSocket (quote)**, chart candles, zone daily OHLC | Done (`DhanReferenceFeed`, `DhanMarketDataWebSocketService`, `PreferDhanForDisplay`) |
| **2 — Derivatives display** | NSE/BSE F&O scrip map, option chart + LTP | Done (`DhanScripMaster` FNO, `GetFnoCandlesAsync`) |
| **3 — Broker abstraction** | `DhanBrokerMarketClient` implements `IBrokerMarketClient` | Done |
| **4 — Orders** | `DhanOrderClient` implements `IBrokerOrderClient` (place/modify/cancel, positions, trades) | Done (margin preview / convert TBD) |
| **5 — Runtime wiring** | `ReplaceMStockBroker` switches DI; m.Stock WebSocket disabled | Done |
| **6 — UI / API** | Capabilities `dhanOnly`, session provider `dhan`, no OTP when Dhan-only | Done |
| **7 — Tests** | `DhanOrderMappingTests`, `BrokerConnectionManagerDhanTests`, test kit for `BrokerConnectionManager` | Done |
| **8 — UI polish** | Dhan status bar (no OTP), broker hub hides m.Stock when `dhanOnly` | Done |
| **9 — Funds** | Dhan `GET /fundlimit` → session available/utilized | Done |

## Configuration

User secrets or environment:

```bash
Dhan__Enabled=true
Dhan__ReplaceMStockBroker=true
Dhan__PreferDhanForDisplay=true
Dhan__ClientId=<dhan-client-id>
Dhan__AccessToken=<dhan-access-token>
```

Legacy m.Stock keys are ignored for market/orders when `ReplaceMStockBroker` is true. OTP endpoints return a short message pointing to Dhan credentials.

## Verification checklist

1. Restart backend after `stop-app.ps1`.
2. `GET /api/broker/capabilities` → `dhanOnly: true`, `brokerConnected: true`.
3. `GET /api/board` → feed contains `Dhan websocket` (market hours) or `Dhan (prices/charts)`; `quoteVerified` count approaches full board.
4. Open NIFTY 5m chart — candles from Dhan; no m.Stock OTP required.
5. `dotnet test` in `backend/tests/TradeWithBeast.Tests`.

## Rollback

Set `Dhan__ReplaceMStockBroker=false` and `Dhan__Enabled=false`, restart, use m.Stock OTP as before.