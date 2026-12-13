using TradeWithBeast.Models;

namespace TradeWithBeast.Services.MarketData;

/// <summary>Rebuild Redis chart keys from Timescale rows (shared by pipeline preload and history backfill).</summary>
public static class PlatformChartCacheWarmer
{
    public static async Task WarmSymbolIntervalAsync(
        ICandleStore store,
        RedisChartSeriesCache redis,
        string symbol,
        string interval,
        CancellationToken cancellationToken = default)
    {
        foreach (var depth in new[] { ChartLoadDepth.Fast, ChartLoadDepth.Mid, ChartLoadDepth.Full })
        {
            var maxBars = MaxBarsForDepth(depth);
            var rows = await store.ReadCandlesAsync(symbol, interval, maxBars, cancellationToken);
            if (rows.Count == 0)
            {
                continue;
            }

            var candles = ChartSessionMerger.SanitizePlatformChartBars(
                rows.Select(r => new ChartBar(r.BarTime.ToUnixTimeSeconds(), r.Open, r.High, r.Low, r.Close)).ToList(),
                interval,
                symbol);
            if (candles.Count == 0)
            {
                continue;
            }
            var response = new ChartResponse(
                symbol,
                candles,
                candles[^1].Close,
                B2: 0,
                B1: 0,
                S: 0,
                S1: 0,
                S2: 0,
                ChartSource.Platform);

            await redis.SetAsync(symbol, interval, depth, response, cancellationToken);
            ChartPlatformMetrics.RecordRedisPreloadRefresh();
        }
    }

    private static int MaxBarsForDepth(ChartLoadDepth depth) => depth switch
    {
        ChartLoadDepth.Fast => 80,
        ChartLoadDepth.Mid => 250,
        _ => 800,
    };
}