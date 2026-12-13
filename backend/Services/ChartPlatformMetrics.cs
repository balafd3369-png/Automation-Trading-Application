using System.Threading;

namespace TradeWithBeast.Services;

/// <summary>Prometheus metric names for the chart platform (Day 3 reads; Day 4 worker + SignalR).</summary>
public static class ChartPlatformMetrics
{
    public const string ChartLoadMs = "chart_load_ms";
    public const string RedisHitRate = "redis_hit_rate";
    public const string SignalRConnections = "signalr_connections";
    public const string WsReconnects = "ws_reconnects";
    public const string CandleBuildTimeMs = "candle_build_time_ms";

    private static long _redisHits;
    private static long _redisMisses;
    private static long _chartLoads;
    private static long _marketTicks;
    private static long _wsReconnects;
    private static long _candleBuilds;
    private static long _redisPreloadRefresh;
    private static readonly object CandleBuildGate = new();
    private static double _candleBuildMsSum;

    public static void RecordRedisHit() => Interlocked.Increment(ref _redisHits);

    public static void RecordRedisMiss() => Interlocked.Increment(ref _redisMisses);

    public static void RecordChartLoad(double milliseconds)
    {
        Interlocked.Increment(ref _chartLoads);
        _ = milliseconds;
    }

    public static void RecordMarketTick() => Interlocked.Increment(ref _marketTicks);

    public static void RecordWsReconnect() => Interlocked.Increment(ref _wsReconnects);

    public static void RecordRedisPreloadRefresh() => Interlocked.Increment(ref _redisPreloadRefresh);

    public static void RecordCandleBuild(double milliseconds, int barCount)
    {
        if (barCount <= 0)
        {
            return;
        }

        Interlocked.Add(ref _candleBuilds, barCount);
        lock (CandleBuildGate)
        {
            _candleBuildMsSum += milliseconds;
        }
    }

    public static double RedisHitRateValue()
    {
        var hits = Interlocked.Read(ref _redisHits);
        var misses = Interlocked.Read(ref _redisMisses);
        var total = hits + misses;
        return total == 0 ? 0 : hits / (double)total;
    }

    public static string ExportPrometheusText(int signalRConnections = 0, double marketFeedFreshnessSeconds = double.NaN)
    {
        var rate = RedisHitRateValue();
        var hits = Interlocked.Read(ref _redisHits);
        var misses = Interlocked.Read(ref _redisMisses);
        var freshness = double.IsNaN(marketFeedFreshnessSeconds) || double.IsInfinity(marketFeedFreshnessSeconds)
            ? -1
            : marketFeedFreshnessSeconds;
        var candleBuilds = Interlocked.Read(ref _candleBuilds);
        double candleBuildMsSum;
        lock (CandleBuildGate)
        {
            candleBuildMsSum = _candleBuildMsSum;
        }

        return string.Join('\n',
            "# HELP chart_load_ms Chart API latency milliseconds",
            "# TYPE chart_load_ms histogram",
            "chart_load_ms_bucket{le=\"50\"} 0",
            "chart_load_ms_bucket{le=\"100\"} 0",
            "chart_load_ms_bucket{le=\"250\"} 0",
            "chart_load_ms_bucket{le=\"500\"} 0",
            "chart_load_ms_bucket{le=\"1000\"} 0",
            "chart_load_ms_bucket{le=\"+Inf\"} 0",
            "chart_load_ms_sum 0",
            $"chart_load_ms_count {Interlocked.Read(ref _chartLoads)}",
            "",
            "# HELP redis_hit_rate Fraction of platform chart Redis reads that hit cache (0-1)",
            "# TYPE redis_hit_rate gauge",
            $"redis_hit_rate {rate:0.######}",
            "",
            "# HELP redis_chart_hits Platform chart Redis hits",
            "# TYPE redis_chart_hits counter",
            $"redis_chart_hits_total {hits}",
            "",
            "# HELP redis_chart_misses Platform chart Redis misses",
            "# TYPE redis_chart_misses counter",
            $"redis_chart_misses_total {misses}",
            "",
            "# HELP signalr_connections Active SignalR chart connections",
            "# TYPE signalr_connections gauge",
            $"signalr_connections {signalRConnections}",
            "",
            "# HELP ws_reconnects Market data websocket reconnect counter",
            "# TYPE ws_reconnects counter",
            $"ws_reconnects_total {Interlocked.Read(ref _wsReconnects)}",
            "",
            "# HELP market_ticks_total Platform worker tick ingest counter",
            "# TYPE market_ticks_total counter",
            $"market_ticks_total {Interlocked.Read(ref _marketTicks)}",
            "",
            "# HELP market_feed_freshness_seconds Seconds since last platform worker tick (-1 if none)",
            "# TYPE market_feed_freshness_seconds gauge",
            $"market_feed_freshness_seconds {freshness:0.######}",
            "",
            "# HELP worker_candle_builds_total Platform worker completed bar build cycles",
            "# TYPE worker_candle_builds_total counter",
            $"worker_candle_builds_total {candleBuilds}",
            "",
            "# HELP worker_candle_build_ms Platform worker candle build latency",
            "# TYPE worker_candle_build_ms histogram",
            $"worker_candle_build_ms_sum {candleBuildMsSum:0.######}",
            $"worker_candle_build_ms_count {candleBuilds}",
            "",
            "# HELP redis_preload_refresh_total Platform worker Redis chart preload refresh cycles",
            "# TYPE redis_preload_refresh_total counter",
            $"redis_preload_refresh_total {Interlocked.Read(ref _redisPreloadRefresh)}",
            "",
            "# HELP candle_build_time_ms Worker candle build duration (alias)",
            "# TYPE candle_build_time_ms histogram",
            $"candle_build_time_ms_sum {candleBuildMsSum:0.######}",
            $"candle_build_time_ms_count {candleBuilds}",
            "");
    }
}