using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

public sealed class RedisTimescaleChartHistoryProvider : IChartHistoryProvider
{
    private readonly ChartOptions _options;
    private readonly ICandleStore _store;
    private readonly RedisChartSeriesCache _redis;
    private readonly MockMarketService _market;
    private readonly ILogger<RedisTimescaleChartHistoryProvider> _log;

    public RedisTimescaleChartHistoryProvider(
        IOptions<ChartOptions> options,
        ICandleStore store,
        RedisChartSeriesCache redis,
        MockMarketService market,
        ILogger<RedisTimescaleChartHistoryProvider> log)
    {
        _options = options.Value;
        _store = store;
        _redis = redis;
        _market = market;
        _log = log;
    }

    public string ProviderName => "Platform";

    public async Task<ChartResponse?> GetChartAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var symbol = name.Trim().ToUpperInvariant();
        var cached = await _redis.TryGetAsync(symbol, interval, depth, cancellationToken);
        if (cached is not null)
        {
            _log.LogInformation(
                "PlatformChart RedisHit {Symbol} {Interval} {Depth} {Bars}",
                symbol,
                interval,
                depth,
                cached.Candles.Count);
            ChartPlatformMetrics.RecordRedisHit();
            ChartPlatformReadContext.SetRead("redis", ComputeDataAgeSec(cached));
            var sanitizedHit = SanitizeCachedPlatformChart(cached, interval, symbol);
            return PlatformChartZoneMerger.MergeBoardZones(sanitizedHit, _market);
        }

        _log.LogInformation("PlatformChart RedisMiss {Symbol} {Interval} {Depth}", symbol, interval, depth);
        ChartPlatformMetrics.RecordRedisMiss();

        if (string.IsNullOrWhiteSpace(_options.TimescaleConnection))
        {
            _log.LogWarning("Platform chart read skipped — Timescale connection not configured");
            return null;
        }

        var maxBars = MaxBarsForDepth(depth);
        var rows = await _store.ReadCandlesAsync(symbol, interval, maxBars, cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }

        _log.LogInformation(
            "PlatformChart TimescaleRead {Symbol} {Interval} {Depth} {Bars}",
            symbol,
            interval,
            depth,
            rows.Count);

        var raw = rows
            .Select(r => new ChartBar(r.BarTime.ToUnixTimeSeconds(), r.Open, r.High, r.Low, r.Close))
            .ToList();
        var candles = ChartSessionMerger.SanitizePlatformChartBars(raw, interval, symbol);
        if (candles.Count == 0)
        {
            return null;
        }

        var last = candles[^1].Close;
        var response = new ChartResponse(
            symbol,
            candles,
            last,
            B2: 0,
            B1: 0,
            S: 0,
            S1: 0,
            S2: 0,
            ChartSource.Platform);

        await _redis.SetAsync(symbol, interval, depth, response, cancellationToken);
        ChartPlatformReadContext.SetRead("timescale", ComputeDataAgeSec(response));
        return PlatformChartZoneMerger.MergeBoardZones(response, _market);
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
    {
        var ok = !string.IsNullOrWhiteSpace(_options.TimescaleConnection);
        return Task.FromResult(ok);
    }

    private static int MaxBarsForDepth(ChartLoadDepth depth) => depth switch
    {
        ChartLoadDepth.Fast => 80,
        ChartLoadDepth.Mid => 250,
        _ => 800,
    };

    private static ChartResponse SanitizeCachedPlatformChart(ChartResponse chart, string interval, string symbol)
    {
        if (interval.Equals("day", StringComparison.OrdinalIgnoreCase))
        {
            return chart;
        }

        var candles = ChartSessionMerger.SanitizePlatformChartBars(chart.Candles, interval, symbol);
        return chart with { Candles = candles, Last = candles.Count > 0 ? candles[^1].Close : chart.Last };
    }

    private static int ComputeDataAgeSec(ChartResponse chart)
    {
        if (chart.Candles.Count == 0)
        {
            return int.MaxValue;
        }

        var tailUnix = chart.Candles[^1].Time;
        var tail = DateTimeOffset.FromUnixTimeSeconds(tailUnix);
        var age = (int)Math.Max(0, (DateTimeOffset.UtcNow - tail).TotalSeconds);
        return age;
    }
}