using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services.MarketData;

public sealed class RedisChartSeriesCache
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ChartOptions _options;
    private readonly ChartRedisConnection _redis;
    private readonly ILogger<RedisChartSeriesCache> _log;

    public RedisChartSeriesCache(
        IOptions<ChartOptions> options,
        ChartRedisConnection redis,
        ILogger<RedisChartSeriesCache> log)
    {
        _options = options.Value;
        _redis = redis;
        _log = log;
    }

    public static string CacheKey(string symbol, string interval, ChartLoadDepth depth) =>
        $"chart:{symbol.ToUpperInvariant()}:{interval}:{DepthSuffix(depth)}";

    private static string DepthSuffix(ChartLoadDepth depth) => depth switch
    {
        ChartLoadDepth.Fast => "fast",
        ChartLoadDepth.Mid => "mid",
        _ => "full",
    };

    public async Task<ChartResponse?> TryGetAsync(
        string symbol,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default)
    {
        var mux = _redis.Multiplexer;
        if (mux is null || !mux.IsConnected)
        {
            return null;
        }

        var key = CacheKey(symbol, interval, depth);
        try
        {
            var db = mux.GetDatabase();
            var value = await db.StringGetAsync(key).WaitAsync(cancellationToken);
            if (value.IsNullOrEmpty)
            {
                return null;
            }

            return JsonSerializer.Deserialize<ChartResponse>(value.ToString(), JsonOptions);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Redis chart get failed for {Key}", key);
            return null;
        }
    }

    public async Task InvalidateAsync(string symbol, string interval, CancellationToken cancellationToken = default)
    {
        var mux = _redis.Multiplexer;
        if (mux is null || !mux.IsConnected)
        {
            return;
        }

        var db = mux.GetDatabase();
        foreach (var depth in new[] { ChartLoadDepth.Fast, ChartLoadDepth.Mid, ChartLoadDepth.Full })
        {
            var key = CacheKey(symbol, interval, depth);
            try
            {
                await db.KeyDeleteAsync(key).WaitAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Redis chart delete failed for {Key}", key);
            }
        }
    }

    public async Task SetAsync(
        string symbol,
        string interval,
        ChartLoadDepth depth,
        ChartResponse chart,
        CancellationToken cancellationToken = default)
    {
        var mux = _redis.Multiplexer;
        if (mux is null || !mux.IsConnected)
        {
            return;
        }

        var key = CacheKey(symbol, interval, depth);
        var ttl = TimeSpan.FromSeconds(Math.Clamp(_options.RedisChartTtlSeconds, 5, 3600));
        try
        {
            var payload = JsonSerializer.Serialize(chart, JsonOptions);
            var db = mux.GetDatabase();
            await db.StringSetAsync(key, payload, ttl).WaitAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Redis chart set failed for {Key}", key);
        }
    }
}