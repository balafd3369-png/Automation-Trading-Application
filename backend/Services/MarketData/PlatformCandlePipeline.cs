using System.Diagnostics;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;
using TradeWithBeast.Hubs;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

public sealed class PlatformCandlePipeline
{
    public static readonly string[] PlatformSymbols = ["NIFTY", "BANKNIFTY", "FINNIFTY", "MIDCPNIFTY", "NATURALGAS"];

    private static readonly string[] Intervals = ["minute", "5minute", "15minute", "60minute"];

    private static readonly IReadOnlyDictionary<string, decimal> DemoLastBySymbol =
        new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase)
        {
            ["NIFTY"] = 25_000m,
            ["BANKNIFTY"] = 52_000m,
            ["FINNIFTY"] = 23_000m,
            ["MIDCPNIFTY"] = 13_000m,
            ["NATURALGAS"] = 230m,
        };

    private readonly IOptionsMonitor<ChartOptions> _options;
    private readonly ICandleStore _store;
    private readonly RedisChartSeriesCache _redis;
    private readonly IHubContext<ChartHub> _hub;
    private readonly SignalRServerHealthTracker _signalRHealth;
    private readonly ILogger<PlatformCandlePipeline> _log;
    private readonly object _gate = new();
    private readonly Dictionary<string, SymbolState> _symbols = new(StringComparer.OrdinalIgnoreCase);

    public PlatformCandlePipeline(
        IOptionsMonitor<ChartOptions> options,
        ICandleStore store,
        RedisChartSeriesCache redis,
        IHubContext<ChartHub> hub,
        SignalRServerHealthTracker signalRHealth,
        ILogger<PlatformCandlePipeline> log)
    {
        _options = options;
        _store = store;
        _redis = redis;
        _hub = hub;
        _signalRHealth = signalRHealth;
        _log = log;
    }

    public async Task EnsureReadyAsync(CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(_options.CurrentValue.TimescaleConnection))
        {
            return;
        }

        await _store.EnsureSchemaAsync(cancellationToken);
        await WarmPreloadAllAsync(cancellationToken);
    }

    public async Task ProcessTickAsync(
        string symbol,
        decimal last,
        decimal todayOpen,
        CancellationToken cancellationToken = default)
    {
        var chart = _options.CurrentValue;
        if (last <= 0 || !PlatformEquityLiveSupport.IsLivePlatformSymbol(symbol, chart))
        {
            return;
        }

        var isMcxCommodity = CommodityUniverse.IsCommodity(symbol);

        List<(string interval, ChartBar tail)> broadcasts;
        var sw = Stopwatch.StartNew();
        lock (_gate)
        {
            var state = GetOrCreateState(symbol);
            if (todayOpen > 0 && state.TodayOpen <= 0)
            {
                state.TodayOpen = todayOpen;
            }

            if (state.TodayOpen <= 0 && last > 0)
            {
                state.TodayOpen = last;
            }

            if (isMcxCommodity)
            {
                IntradayTickBuilder.RecordMcx(state.Ticks, last);
            }
            else
            {
                IntradayTickBuilder.Record(state.Ticks, last);
            }

            broadcasts = [];
            foreach (var interval in Intervals)
            {
                var bars = isMcxCommodity
                    ? IntradayTickBuilder.BuildBarsForMcx(state.Ticks, interval, state.TodayOpen)
                    : IntradayTickBuilder.BuildBars(state.Ticks, interval, state.TodayOpen);
                if (bars.Count == 0)
                {
                    continue;
                }

                state.LastBars[interval] = bars;
                broadcasts.Add((interval, bars[^1]));
            }
        }

        if (broadcasts.Count == 0)
        {
            return;
        }

        try
        {
            foreach (var (interval, _) in broadcasts)
            {
                List<ChartBar> bars;
                lock (_gate)
                {
                    bars = _symbols[symbol].LastBars[interval].ToList();
                }

                var rows = bars.Select(b => ToRow(symbol, interval, b)).ToList();
                await _store.UpsertCandlesAsync(rows, cancellationToken);
                await RefreshRedisAsync(symbol, interval, cancellationToken);
            }

            sw.Stop();
            ChartPlatformMetrics.RecordCandleBuild(sw.Elapsed.TotalMilliseconds, broadcasts.Count);

            foreach (var (interval, tail) in broadcasts)
            {
                await BroadcastCandleAsync(symbol, interval, tail, cancellationToken);
            }
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Platform candle pipeline failed for {Symbol}", symbol);
        }
    }

    public async Task ProcessDemoTickAsync(string symbol, CancellationToken cancellationToken = default)
    {
        if (!DemoLastBySymbol.TryGetValue(symbol, out var baseLast))
        {
            baseLast = 25_000m;
        }

        var jitter = (decimal)(Random.Shared.NextDouble() * 4 - 2);
        var last = Math.Round(baseLast + jitter, 2);
        var nowIst = NseCashSession.IstNow();
        var isMcxDemo = CommodityUniverse.IsCommodity(symbol);
        var sw = Stopwatch.StartNew();

        foreach (var interval in Intervals)
        {
            var step = ChartSessionMerger.StepMinutes(interval);
            var bucket = isMcxDemo
                ? ChartSessionMerger.BucketStartIstForSession(nowIst, step, McxTradingSession.SessionOpenMinutes)
                : ChartSessionMerger.BucketStartIst(nowIst, step);
            var row = new PlatformCandleRow(
                symbol,
                interval,
                bucket,
                last,
                last,
                last,
                last,
                Volume: 0,
                Source: "demo-worker");
            await _store.UpsertCandlesAsync([row], cancellationToken);
            await RefreshRedisAsync(symbol, interval, cancellationToken);
            var bar = new ChartBar(bucket.ToUnixTimeSeconds(), last, last, last, last);
            await BroadcastCandleAsync(symbol, interval, bar, cancellationToken);
        }

        sw.Stop();
        ChartPlatformMetrics.RecordCandleBuild(sw.Elapsed.TotalMilliseconds, Intervals.Length);
    }

    public async Task WarmPreloadAllAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.CurrentValue.TimescaleConnection))
        {
            return;
        }

        var chart = _options.CurrentValue;
        var symbols = PlatformSymbols
            .Concat(PlatformEquityLiveSupport.GetLiveEquitySymbols(chart))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var symbol in symbols)
        {
            foreach (var interval in Intervals)
            {
                await RefreshRedisAsync(symbol, interval, cancellationToken);
            }
        }
    }

    private Task RefreshRedisAsync(string symbol, string interval, CancellationToken cancellationToken) =>
        PlatformChartCacheWarmer.WarmSymbolIntervalAsync(_store, _redis, symbol, interval, cancellationToken);

    private async Task BroadcastCandleAsync(
        string symbol,
        string interval,
        ChartBar tail,
        CancellationToken cancellationToken)
    {
        var barTime = DateTimeOffset.FromUnixTimeSeconds(tail.Time);
        var payload = new
        {
            symbol = symbol.ToUpperInvariant(),
            interval,
            close = tail.Close,
            open = tail.Open,
            high = tail.High,
            low = tail.Low,
            time = barTime.ToString("O"),
        };

        var group = ChartHub.GroupKey(symbol, interval);
        await _hub.Clients.Group(group).SendAsync(ChartHub.CandleUpdatedEvent, payload, cancellationToken);
        _signalRHealth.RecordHubBroadcast();
    }

    private SymbolState GetOrCreateState(string symbol)
    {
        if (!_symbols.TryGetValue(symbol, out var state))
        {
            state = new SymbolState();
            _symbols[symbol] = state;
        }

        return state;
    }

    private static PlatformCandleRow ToRow(string symbol, string interval, ChartBar bar)
    {
        var barTime = DateTimeOffset.FromUnixTimeSeconds(bar.Time);
        return new PlatformCandleRow(
            symbol,
            interval,
            barTime,
            bar.Open,
            bar.High,
            bar.Low,
            bar.Close,
            Volume: 0,
            Source: PlatformCandleSources.MStockWorker);
    }

    private sealed class SymbolState
    {
        public decimal TodayOpen { get; set; }
        public List<IntradayTickBuilder.Tick> Ticks { get; } = [];
        public Dictionary<string, List<ChartBar>> LastBars { get; } =
            new(StringComparer.OrdinalIgnoreCase);
    }
}