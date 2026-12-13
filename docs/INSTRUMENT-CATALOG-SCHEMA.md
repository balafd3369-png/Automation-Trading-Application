# InstrumentCatalog — schema (Day 1 agreement)

**Interface:** `backend/Services/MarketData/IInstrumentCatalog.cs`  
**Purpose:** One canonical symbol row — stop drifting between `IndexUniverse`, `DhanIndexMap`, m.Stock tokens.

---

## Entity: `InstrumentDescriptor`

| Field | Type | Required | Notes |
|-------|------|----------|-------|
| `CanonicalSymbol` | string | yes | `NIFTY`, `RELIANCE` — API route key |
| `DisplayName` | string | yes | UI label |
| `AssetClass` | enum | yes | `Index`, `Equity`, `Option`, `Future` |
| `Exchange` | string | yes | `NSE`, `BSE` |
| `Segment` | string | yes | Cash / F&O segment for feed |
| `MStockExchangeId` | string? | no | m.Stock REST/WS id |
| `MStockToken` | int? | no | m.Stock instrument token |
| `DhanSecurityId` | string? | no | **Trading plane only** — not for Platform chart read |
| `DhanSegment` | string? | no | Trading |
| `PreloadPriority` | int | yes | 0 = none; 1 = top indices (NIFTY=10, …) |
| `ChartPlatformEnabled` | bool | yes | Phase 1: true for 4 indices only |
| `IsActive` | bool | yes | Delisted / suspended |

---

## Phase 1 preload rows (agreed)

| CanonicalSymbol | PreloadPriority | ChartPlatformEnabled |
|-----------------|-----------------|----------------------|
| NIFTY | 10 | true |
| BANKNIFTY | 9 | true |
| FINNIFTY | 8 | true |
| MIDCPNIFTY | 7 | true |

All **options** → `ChartPlatformEnabled = false` until F&O rows exist.

---

## Storage (Day 3+)

- v1: versioned JSON `data/instrument-catalog.json` loaded at worker + API startup  
- v2: PostgreSQL table `instruments` (same columns)

---

## Migration sources

| Legacy | Maps to |
|--------|---------|
| `Broker/IndexUniverse.cs` | Index `CanonicalSymbol`, tokens |
| `Broker/DhanIndexMap.cs` | `DhanSecurityId` **trading only** |
| m.Stock symbol tables in `MStockAuthClient` | `MStockToken` |

**Rule:** Display plane worker resolves **only** via catalog; Dhan chart REST not used when `Chart:DataPlane=Platform`.