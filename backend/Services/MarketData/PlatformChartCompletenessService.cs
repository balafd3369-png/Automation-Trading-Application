using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

public sealed class PlatformChartCompletenessService
{
    private readonly ICandleStore _store;
    private readonly ChartOptions _options;
    private readonly ILogger<PlatformChartCompletenessService> _log;

    public PlatformChartCompletenessService(
        ICandleStore store,
        IOptions<ChartOptions> options,
        ILogger<PlatformChartCompletenessService> log)
    {
        _store = store;
        _options = options.Value;
        _log = log;
    }

    public async Task<ChartSessionCompletenessResult> EvaluateLastSessionAsync(
        string symbol,
        string interval,
        DateOnly? sessionDateIst = null,
        CancellationToken cancellationToken = default)
    {
        var sym = symbol.Trim().ToUpperInvariant();
        var iv = interval.Trim().ToLowerInvariant();
        var session = sessionDateIst ?? NseCashSession.LastTradedSessionDate();

        if (string.IsNullOrWhiteSpace(_options.TimescaleConnection))
        {
            return ChartSessionCompleteness.Evaluate(sym, iv, session, actualBars: 0);
        }

        var actual = await _store.CountBarsForIstDateAsync(sym, iv, session, cancellationToken);
        var result = ChartSessionCompleteness.Evaluate(sym, iv, session, actual);
        _log.LogInformation(
            "ChartCompleteness {Verdict} {Symbol} {Interval} session={Session} actual={Actual} expected={Expected} pct={Pct:F1}",
            result.Verdict,
            result.Symbol,
            result.Interval,
            result.SessionDateIst,
            result.ActualBars,
            result.ExpectedBars,
            result.CompletenessPercent);
        return result;
    }

    public async Task<IReadOnlyList<ChartSessionCompletenessResult>> AuditSymbolsAsync(
        IEnumerable<string> symbols,
        string interval,
        CancellationToken cancellationToken = default)
    {
        var list = new List<ChartSessionCompletenessResult>();
        foreach (var symbol in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            list.Add(await EvaluateLastSessionAsync(symbol, interval, null, cancellationToken));
        }

        return list;
    }

    public async Task<bool> HasMultiDayHistoricalDepthAsync(
        string symbol,
        string interval,
        CancellationToken cancellationToken = default)
    {
        var (total, days) = await _store.CountStoredDepthAsync(symbol, interval, cancellationToken);
        return ChartSessionCompleteness.HasMultiDayHistoricalDepth(total, days);
    }

    /// <summary>
    /// Audit the last <paramref name="lookbackTradingDays"/> trading sessions for all given
    /// symbols × intervals.  Returns one row per (symbol, interval, session) combination.
    /// </summary>
    public async Task<IReadOnlyList<ChartSessionCompletenessResult>> AuditMultiDayAsync(
        IEnumerable<string> symbols,
        IEnumerable<string> intervals,
        int lookbackTradingDays = 5,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(_options.TimescaleConnection))
        {
            return [];
        }

        var sessionDates = GetPreviousTradingDays(lookbackTradingDays);
        var fromDate     = sessionDates.Count > 0 ? sessionDates[0] : NseCashSession.IstToday();
        var toDate       = sessionDates.Count > 0 ? sessionDates[^1] : NseCashSession.IstToday();
        var results      = new List<ChartSessionCompletenessResult>();

        foreach (var symbol in symbols.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (var interval in intervals.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (cancellationToken.IsCancellationRequested) break;

                var sym = symbol.Trim().ToUpperInvariant();
                var iv  = interval.Trim().ToLowerInvariant();

                var actualCounts = await _store.GetSessionBarCountsAsync(
                    sym, iv, fromDate, toDate, cancellationToken);

                foreach (var sessionDate in sessionDates)
                {
                    if (!NseCashSession.IsTradingDay(sessionDate)) continue;

                    var actual = actualCounts.TryGetValue(sessionDate, out var n) ? n : 0;
                    results.Add(ChartSessionCompleteness.Evaluate(sym, iv, sessionDate, actual));
                }
            }
        }

        return results;
    }

    private static List<DateOnly> GetPreviousTradingDays(int count)
    {
        var result = new List<DateOnly>(count);
        var cursor = NseCashSession.IstNow();
        var date   = DateOnly.FromDateTime(cursor.Date);

        var minutesNow = cursor.Hour * 60 + cursor.Minute;
        if (!NseCashSession.IsTradingDay(date) || minutesNow < 9 * 60 + 15)
        {
            date = date.AddDays(-1);
        }

        for (var i = 0; i < count * 3 && result.Count < count; i++)
        {
            if (NseCashSession.IsTradingDay(date))
            {
                result.Add(date);
            }

            date = date.AddDays(-1);
        }

        result.Reverse();
        return result;
    }
}