namespace TradeWithBeast.Services.MarketData;

/// <summary>m.Stock platform feed state (Day 4 — ticks consumed by <see cref="MarketDataWorker"/>).</summary>
public sealed class MStockPlatformMarketDataFeed : IMarketDataFeed
{
    private readonly object _gate = new();
    private DateTimeOffset? _lastTickUtc;

    public DateTimeOffset? LastTickUtc
    {
        get
        {
            lock (_gate)
            {
                return _lastTickUtc;
            }
        }
    }

    public void RecordTick(DateTimeOffset? exchangeTimestamp = null)
    {
        lock (_gate)
        {
            _lastTickUtc = exchangeTimestamp ?? DateTimeOffset.UtcNow;
        }

        ChartPlatformMetrics.RecordMarketTick();
    }

    public double FreshnessSeconds()
    {
        var last = LastTickUtc;
        if (last is null)
        {
            return double.PositiveInfinity;
        }

        return Math.Max(0, (DateTimeOffset.UtcNow - last.Value).TotalSeconds);
    }
}