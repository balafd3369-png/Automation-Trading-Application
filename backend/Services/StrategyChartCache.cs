using System.Collections.Concurrent;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>
/// Non-blocking chart access for strategy evaluation. Strategies run inside the paper agent's tick lock, so they must
/// never wait on broker chart fetches (rate-limited, can take seconds per symbol across ~70 symbols). Callers get the
/// last chart loaded for the symbol/interval and a background refresh is queued when it is older than
/// <see cref="RefreshAfter"/>. A symbol with no chart yet is skipped for this tick and picked up on a later one.
/// </summary>
public sealed class StrategyChartCache
{
    internal static readonly TimeSpan RefreshAfter = TimeSpan.FromSeconds(30);
    internal static readonly TimeSpan MaxServeAge = TimeSpan.FromMinutes(5);
    private const int MaxConcurrentRefreshes = 3;

    private readonly MockMarketService _market;
    private readonly ILogger<StrategyChartCache> _log;
    private readonly ConcurrentDictionary<string, (ChartResponse Chart, DateTimeOffset LoadedAt)> _charts =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _refreshing = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _refreshSlots = new(MaxConcurrentRefreshes);

    public StrategyChartCache(MockMarketService market, ILogger<StrategyChartCache> log)
    {
        _market = market;
        _log = log;
    }

    public ChartResponse? Get(string symbol, string interval)
    {
        var key = $"{symbol.Trim().ToUpperInvariant()}|{interval}";
        var now = DateTimeOffset.UtcNow;
        var found = _charts.TryGetValue(key, out var entry);
        if (!found || now - entry.LoadedAt >= RefreshAfter)
        {
            QueueRefresh(key, symbol, interval);
        }

        return found && now - entry.LoadedAt < MaxServeAge ? entry.Chart : null;
    }

    private void QueueRefresh(string key, string symbol, string interval)
    {
        if (!_refreshing.TryAdd(key, 0))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            await _refreshSlots.WaitAsync();
            try
            {
                var chart = await _market.ChartAsync(symbol, interval, CancellationToken.None);
                if (chart is not null && chart.Candles.Count > 0)
                {
                    _charts[key] = (chart, DateTimeOffset.UtcNow);
                }
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Strategy chart refresh failed for {Symbol} {Interval}", symbol, interval);
            }
            finally
            {
                _refreshSlots.Release();
                _refreshing.TryRemove(key, out _);
            }
        });
    }
}
