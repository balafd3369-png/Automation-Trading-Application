using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Adapter over existing <see cref="MockMarketService.ChartAsync"/> — no new logic (Day 2).
/// </summary>
public sealed class LegacyCompositeChartHistoryProvider : IChartHistoryProvider
{
    private readonly MockMarketService _market;
    private readonly ChartOptions _chart;

    public LegacyCompositeChartHistoryProvider(
        MockMarketService market,
        IOptions<ChartOptions> chart)
    {
        _market = market;
        _chart = chart.Value;
    }

    /// <inheritdoc />
    public string ProviderName => "Legacy";

    public async Task<ChartResponse?> GetChartAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default)
    {
        var chart = await _market.ChartAsync(name, interval, cancellationToken, depth);
        if (chart is not null)
        {
            // Strip broker-generated phantom bars (identical OHLC forward-fills at session end).
            // Applied here so ALL legacy-path symbols (stocks, SENSEX, indices via Dhan) are covered.
            if (!interval.Equals("day", StringComparison.OrdinalIgnoreCase) && chart.Candles.Count > 0)
            {
                var cleaned = ChartSessionMerger.StripTrailingPhantomBars(chart.Candles.ToList());
                if (cleaned.Count != chart.Candles.Count)
                {
                    chart = chart with
                    {
                        Candles = cleaned,
                        Last    = cleaned.Count > 0 ? cleaned[^1].Close : chart.Last,
                    };
                }
            }

            var age = chart.Candles.Count > 0
                ? (int)Math.Max(0, (DateTimeOffset.UtcNow - DateTimeOffset.FromUnixTimeSeconds(chart.Candles[^1].Time)).TotalSeconds)
                : int.MaxValue;
            ChartPlatformReadContext.SetRead("legacy", age);
        }

        return chart;
    }

    public async Task<IReadOnlyList<ChartBar>> GetHistoryAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default)
    {
        var chart = await GetChartAsync(name, interval, depth, cancellationToken);
        return chart?.Candles ?? [];
    }

    public Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default)
        => Task.FromResult(true);
}