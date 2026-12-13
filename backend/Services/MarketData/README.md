# MarketData — locked boundaries

Created in **Phase 0 (Monday Step 2)**. Interfaces only — **no implementations**, **no DI registration** until Day 2+.

```
MarketData/
├── IMarketDataFeed.cs       → worker feed plug-in (MStockFeed, FyersFeed later)
├── IChartHistoryProvider.cs → API chart read path (Redis/Timescale later)
├── IInstrumentCatalog.cs    → canonical NIFTY, BANKNIFTY, FINNIFTY, equities
└── README.md
```

See `docs/PHASE0-LOCKED-ARCHITECTURE-AND-IMPLEMENTATION.md`.