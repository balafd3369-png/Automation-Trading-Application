# MIDCPNIFTY — m.Stock feed mapping (Phase 1A)

**Verified:** 2026-11-22 (Agent B)  
**Source:** [mStock Trading API Annexure — Index Tokens](https://tradingapi.mstock.com/docs/v1/Annexure/) (NIFTYMIDSELECT)

| Field | Value |
|-------|-------|
| Canonical symbol | `MIDCPNIFTY` |
| NSE index name | NIFTY MID SELECT (display: NIFTY MIDCAP 150 on some masters) |
| **m.Stock instrument token** | **26074** |
| Quote keys | `NSE:NIFTY MID SELECT`, `NSE:MIDCPNIFTY` |
| Worker subscribe | `MarketDataWorker.PlatformIndexTokens` includes `26074` |
| Platform pipeline | `PlatformCandlePipeline.PlatformSymbols` |

**Peer tokens:** NIFTY `26000`, BANKNIFTY `26009`, FINNIFTY `26037`, MIDCPNIFTY `26074`.

**Live verify (optional):** WS tick with token `26074` resolves to board `MIDCPNIFTY` via `IndexUniverse.TryResolveBoardByInstrumentToken`.