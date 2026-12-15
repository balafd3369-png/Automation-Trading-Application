using Microsoft.Extensions.Logging;
using TradeWithBeast.Broker;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

public sealed class PlatformHistoryBackfillService
{
    private readonly IBrokerMarketClient _broker;
    private readonly ICandleStore _store;
    private readonly RedisChartSeriesCache _redis;
    private readonly NseEquityInstrumentTokenResolver _equityTokens;
    private readonly ILogger<PlatformHistoryBackfillService> _log;

    public PlatformHistoryBackfillService(
        IBrokerMarketClient broker,
        ICandleStore store,
        RedisChartSeriesCache redis,
        NseEquityInstrumentTokenResolver equityTokens,
        ILogger<PlatformHistoryBackfillService> log)
    {
        _broker = broker;
        _store = store;
        _redis = redis;
        _equityTokens = equityTokens;
        _log = log;
    }

    public async Task<PlatformHistoryBackfillResult> RunAsync(
        PlatformHistoryBackfillRequest request,
        CancellationToken cancellationToken = default)
    {
        var symbol = request.Symbol.Trim().ToUpperInvariant();
        var interval = NormalizeInterval(request.Interval);
        var exchange = IndexUniverse.DefaultExchange(symbol);
        var seedToken = IndexUniverse.DefaultInstrumentToken(symbol);
        if (seedToken <= 0 && !IndexUniverse.IsIndex(symbol))
        {
            seedToken = await _equityTokens.ResolveAsync(symbol, cancellationToken);
        }

        var tokenCandidates = IndexUniverse.IsIndex(symbol)
            ? IndexUniverse.ChartInstrumentTokens(symbol, seedToken)
            : seedToken > 0
                ? (IReadOnlyList<int>)[seedToken]
                : [];

        if (tokenCandidates.Count == 0)
        {
            return new PlatformHistoryBackfillResult(symbol, interval, Fetched: 0, Upserted: 0, SyntheticRemoved: 0, false,
                "Unknown symbol or instrument token. For equities, complete m.Stock login and ensure NSE:SYMBOL-EQ quote returns instrument_token.");
        }

        if (!_broker.HasSession)
        {
            return new PlatformHistoryBackfillResult(symbol, interval, 0, 0, 0, false,
                "m.Stock session missing. Set MStock:AccessToken or complete broker login.");
        }

        var ist = IndiaStandardTime.Zone;
        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var sessionEnd = new DateTimeOffset(
            DateTime.SpecifyKind(nowIst.Date.AddHours(15).AddMinutes(30), DateTimeKind.Unspecified),
            ist.GetUtcOffset(nowIst.Date.AddHours(15).AddMinutes(30)));
        var toIst = nowIst < sessionEnd ? nowIst : sessionEnd;
        var fromIst = toIst.Date.AddDays(-Math.Clamp(request.LookbackCalendarDays, 1, 730)).AddHours(9).AddMinutes(15);
        var from = new DateTimeOffset(
            DateTime.SpecifyKind(fromIst, DateTimeKind.Unspecified),
            ist.GetUtcOffset(fromIst));

        var brokerInterval = MapBrokerInterval(interval);
        var chunkDays = ChunkCalendarDaysForBrokerInterval(brokerInterval);

        _log.LogInformation(
            "Platform history backfill {Symbol} {Interval} from {From} to {To} chunkDays={ChunkDays}",
            symbol,
            interval,
            from,
            toIst,
            chunkDays);

        IReadOnlyList<DayCandle> candles = [];
        foreach (var tryToken in tokenCandidates)
        {
            candles = await HistoricalChartLoader.LoadChunkedForBoardAsync(
                _broker,
                symbol,
                exchange,
                tryToken,
                brokerInterval,
                from,
                toIst,
                chunkDays,
                cancellationToken);
            if (candles.Count > 0)
            {
                _log.LogInformation(
                    "Platform history backfill {Symbol} loaded {Bars} bars with token {Token}",
                    symbol,
                    candles.Count,
                    tryToken);
                break;
            }

            _log.LogWarning(
                "Platform history backfill {Symbol} token {Token} returned zero candles; trying next.",
                symbol,
                tryToken);
        }

        // m.Stock historical omits the in-progress session; today's bars only come from the intraday endpoint.
        if (NseCashSession.IsTradingDay(DateOnly.FromDateTime(nowIst.Date))
            && nowIst.TimeOfDay >= new TimeSpan(9, 15, 0))
        {
            var today = await LoadTodayIntradayAsync(symbol, exchange, tokenCandidates, brokerInterval, nowIst, cancellationToken);
            if (today.Count > 0)
            {
                candles = candles
                    .Concat(today)
                    .GroupBy(c => c.Time.ToUnixTimeSeconds())
                    .Select(g => g.Last())
                    .OrderBy(c => c.Time)
                    .ToList();
            }
        }

        if (candles.Count == 0)
        {
            return new PlatformHistoryBackfillResult(symbol, interval, 0, 0, 0, false,
                "m.Stock historical returned zero candles for all instrument tokens.");
        }

        // Strip phantom bars injected by m.Stock for untraded end-of-session periods.
        // These are trailing identical-OHLC candles (H−L ≤ 0.10, body-less, forward-filled close).
        // Convert to ChartBar list, strip phantoms, then map back to PlatformCandleRow.
        var rawBars = candles
            .OrderBy(c => c.Time.ToUnixTimeSeconds())
            .Select(c => new TradeWithBeast.Models.ChartBar(c.Time.ToUnixTimeSeconds(), c.Open, c.High, c.Low, c.Close))
            .ToList();
        var cleanBars = ChartSessionMerger.StripTrailingPhantomBars(rawBars);

        if (cleanBars.Count < rawBars.Count)
        {
            _log.LogInformation(
                "[BACKFILL] Stripped {Count} phantom end-of-session bar(s) from {Symbol}/{Interval} before upsert.",
                rawBars.Count - cleanBars.Count, symbol, interval);
        }

        var rows = cleanBars
            .Select(b => new PlatformCandleRow(
                symbol,
                interval,
                DateTimeOffset.FromUnixTimeSeconds(b.Time),
                b.Open,
                b.High,
                b.Low,
                b.Close,
                Volume: 0,
                Source: PlatformCandleSources.MStockHistorical))
            .ToList();

        var syntheticRemoved = 0;
        if (request.ClearSyntheticBeforeWarm)
        {
            syntheticRemoved = await _store.DeleteCandlesBySourcesAsync(
                symbol,
                interval,
                PlatformCandleSources.SyntheticSources,
                cancellationToken);
        }

        await _store.UpsertHistoricalCandlesAsync(rows, cancellationToken);

        await _redis.InvalidateAsync(symbol, interval, cancellationToken);
        await PlatformChartCacheWarmer.WarmSymbolIntervalAsync(_store, _redis, symbol, interval, cancellationToken);

        _log.LogInformation(
            "Platform history backfill complete {Symbol} {Interval} fetched={Fetched} syntheticRemoved={Removed}",
            symbol,
            interval,
            rows.Count,
            syntheticRemoved);

        return new PlatformHistoryBackfillResult(
            symbol,
            interval,
            candles.Count,
            rows.Count,
            syntheticRemoved,
            true,
            null);
    }

    private async Task<IReadOnlyList<DayCandle>> LoadTodayIntradayAsync(
        string symbol,
        string exchange,
        IReadOnlyList<int> tokenCandidates,
        string brokerInterval,
        DateTimeOffset nowIst,
        CancellationToken cancellationToken)
    {
        var todayIst = nowIst.Date;
        foreach (var token in tokenCandidates)
        {
            IReadOnlyList<DayCandle> raw;
            try
            {
                raw = await _broker.GetIntradayCandlesAsync(exchange, token, brokerInterval, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Platform intraday backfill {Symbol} token {Token} failed.", symbol, token);
                continue;
            }

            var today = raw
                .Where(c => TimeZoneInfo.ConvertTime(c.Time, IndiaStandardTime.Zone).Date == todayIst)
                .ToList();
            if (today.Count > 0)
            {
                _log.LogInformation(
                    "Platform intraday backfill {Symbol} {Interval} loaded {Bars} today bars with token {Token}",
                    symbol,
                    brokerInterval,
                    today.Count,
                    token);
                return today;
            }
        }

        return [];
    }

    public static string NormalizeInterval(string interval) => interval switch
    {
        "1m" or "1minute" or "minute" => "minute",
        "5m" or "5minute" => "5minute",
        "15m" or "15minute" => "15minute",
        _ => interval.Trim().ToLowerInvariant(),
    };

    internal static string MapBrokerInterval(string platformInterval) => platformInterval switch
    {
        "minute" => "minute",
        "5minute" => "5minute",
        "15minute" => "15minute",
        _ => platformInterval,
    };

    /// <summary>m.Stock caps each historical request at 1000 candles; chunk sizes stay under that per session math.</summary>
    internal static int ChunkCalendarDaysForBrokerInterval(string brokerInterval) => brokerInterval switch
    {
        "minute" => 1,
        "5minute" => 8,
        "15minute" => 20,
        _ => 5,
    };
}

public sealed record PlatformHistoryBackfillRequest(
    string Symbol = "NIFTY",
    string Interval = "5minute",
    int LookbackCalendarDays = 30,
    bool ClearSyntheticBeforeWarm = true);

public sealed record PlatformHistoryBackfillResult(
    string Symbol,
    string Interval,
    int Fetched,
    int Upserted,
    int SyntheticRemoved,
    bool Success,
    string? Error);