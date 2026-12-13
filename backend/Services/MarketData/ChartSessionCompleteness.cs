using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

/// <summary>Expected vs actual intraday bars for the last traded cash session (Timescale audit + display gate).</summary>
public static class ChartSessionCompleteness
{
    private const decimal PassThreshold = 95m;
    private const decimal WarnThreshold = 80m;

    /// <summary>Full NSE cash session length in minutes (09:15–15:30 exclusive end).</summary>
    public const int CashSessionMinutes = (15 * 60 + 30) - (9 * 60 + 15);

    public static int ExpectedBarsForCompleteCashSession(string interval)
    {
        var step = ChartSessionMerger.StepMinutes(interval);
        if (step <= 0)
        {
            return 0;
        }

        return CashSessionMinutes / step;
    }

    public static int ExpectedBarsForSession(string interval, DateOnly sessionDate)
    {
        var nowIst = ChartSessionMerger.IstNow();
        var today = DateOnly.FromDateTime(nowIst.Date);
        if (sessionDate == today && NseCashSession.IsLiveIntradayWindowNow())
        {
            return ChartSessionMerger.MinExpectedTodayBars(nowIst, interval);
        }

        if (sessionDate == today && NseCashSession.IsTradingDay(today))
        {
            var closeProbe = ChartSessionMerger.SessionEndIst(sessionDate.ToDateTime(TimeOnly.MinValue)).AddMinutes(-5);
            return ChartSessionMerger.MinExpectedTodayBars(closeProbe, interval);
        }

        return ExpectedBarsForCompleteCashSession(interval);
    }

    public static ChartSessionCompletenessResult Evaluate(
        string symbol,
        string interval,
        DateOnly sessionDateIst,
        int actualBars)
    {
        if (interval.Equals("day", StringComparison.OrdinalIgnoreCase))
        {
            return new ChartSessionCompletenessResult(
                symbol,
                interval,
                sessionDateIst,
                ExpectedBars: 1,
                ActualBars: Math.Max(1, actualBars),
                CompletenessPercent: 100m,
                ChartCompletenessVerdict.Pass,
                "Daily charts skip intraday completeness.");
        }

        var expected = ExpectedBarsForSession(interval, sessionDateIst);
        if (expected <= 0)
        {
            return new ChartSessionCompletenessResult(
                symbol,
                interval,
                sessionDateIst,
                0,
                actualBars,
                0m,
                ChartCompletenessVerdict.Fail,
                "No expected bars (pre-session or non-trading day).");
        }

        var percent = expected > 0 ? Math.Round(100m * actualBars / expected, 1) : 0m;
        var verdict = percent >= PassThreshold
            ? ChartCompletenessVerdict.Pass
            : percent >= WarnThreshold
                ? ChartCompletenessVerdict.Warn
                : ChartCompletenessVerdict.Fail;
        var detail =
            $"{symbol} {interval} {sessionDateIst:yyyy-MM-dd}: {actualBars}/{expected} ({percent:F1}%) → {verdict}";
        return new ChartSessionCompletenessResult(
            symbol,
            interval,
            sessionDateIst,
            expected,
            actualBars,
            percent,
            verdict,
            detail);
    }

    public static bool PlatformChartTrusted(ChartCompletenessVerdict verdict) =>
        verdict == ChartCompletenessVerdict.Pass;

    /// <summary>Minimum Timescale depth to serve Platform intraday history when today's session gate fails.</summary>
    public const int PlatformHistoricalMinBars = 80;

    public const int PlatformHistoricalMinDistinctDays = 2;

    public static bool HasMultiDayHistoricalDepth(int totalBars, int distinctSessionDays) =>
        totalBars >= PlatformHistoricalMinBars && distinctSessionDays >= PlatformHistoricalMinDistinctDays;
}