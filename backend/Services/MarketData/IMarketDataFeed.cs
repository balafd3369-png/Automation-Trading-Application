namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Market-data plane boundary (Phase 0 — interface only).
/// v1 implementation: <c>MStockFeed</c> inside <c>MarketDataWorker</c> (Day 4).
/// Do not call brokers from API controllers — only feed implementations in the worker.
/// </summary>
public interface IMarketDataFeed
{
    DateTimeOffset? LastTickUtc { get; }
}