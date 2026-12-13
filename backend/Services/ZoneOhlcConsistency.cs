using TradeWithBeast.Broker;
using TradeWithBeast.Formulas;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>Single source of truth for Sabo B1/B2/S1/S2 inputs (completed sessions + today open).</summary>
public static class ZoneOhlcConsistency
{
    public const string SourceBroker = "broker";
    public const string SourceDhan = "dhan-daily";
    public const string SourceArchive = "archive";
    public const string SourceOracleMirror = "oracle-mirror";

    public static readonly string NseOracleSymbol = "NIFTY";
    public static readonly string BseOracleSymbol = "SENSEX";

    public sealed record SessionDay(DateOnly TradeDate, decimal High, decimal Low, decimal Close, decimal Open);

    public sealed record ZoneInputs(
        decimal TodayOpen,
        decimal YesterdayHigh,
        decimal YesterdayLow,
        decimal HighTwoDaysAgo,
        decimal LowTwoDaysAgo,
        decimal PreviousClose,
        string Source,
        DateOnly VerifiedForTradeDate);

    public sealed record VerifyResult(bool Ok, string Reason, ZoneInputs? Inputs);

    public static ZoneInputs BuildFromSessions(
        IReadOnlyList<SessionDay> completed,
        decimal todayOpen,
        DateOnly tradeDate,
        string source)
    {
        var yesterday = completed[^1];
        var twoAgo = completed[^2];
        return new ZoneInputs(
            todayOpen,
            yesterday.High,
            yesterday.Low,
            twoAgo.High,
            twoAgo.Low,
            yesterday.Close,
            source,
            tradeDate);
    }

    public static List<SessionDay> CompletedSessionsFromDayCandles(
        IReadOnlyList<DayCandle> candles,
        DateOnly todayIst)
    {
        var ist = IndiaStandardTime.Zone;
        return candles
            .GroupBy(c => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist).Date))
            .Where(g => g.Key < todayIst)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.OrderBy(c => c.Time).ToList();
                return new SessionDay(
                    g.Key,
                    rows.Max(r => r.High),
                    rows.Min(r => r.Low),
                    rows[^1].Close,
                    rows[0].Open);
            })
            .ToList();
    }

    /// <summary>
    /// On non-trading days, Sabo inputs use the last cash session open (not calendar today).
    /// </summary>
    public static (DateOnly TradeDate, decimal TodayOpen) ResolveZoneTradeContext(
        DateOnly calendarToday,
        IReadOnlyList<SessionDay> completed,
        decimal symbolTodayOpen,
        decimal? calendarTodayBarOpen)
    {
        var tradeDate = NseCashSession.IsTradingDay(calendarToday)
            ? calendarToday
            : NseCashSession.LastTradedSessionDate();

        if (NseCashSession.IsTradingDay(calendarToday) && calendarTodayBarOpen is > 0)
        {
            return (tradeDate, calendarTodayBarOpen.Value);
        }

        if (NseCashSession.IsTradingDay(calendarToday) && symbolTodayOpen > 0)
        {
            return (tradeDate, symbolTodayOpen);
        }

        if (completed.Count > 0)
        {
            var last = completed[^1];
            var open = last.Open > 0 ? last.Open : last.Close;
            if (open > 0)
            {
                return (tradeDate, open);
            }
        }

        return (tradeDate, symbolTodayOpen);
    }

    public static VerifyResult Verify(string symbolName, ZoneInputs inputs, decimal priceAnchor)
    {
        if (inputs.TodayOpen <= 0
            || inputs.YesterdayHigh <= 0
            || inputs.YesterdayLow <= 0
            || inputs.HighTwoDaysAgo <= 0
            || inputs.LowTwoDaysAgo <= 0)
        {
            return new(false, "missing-ohlc", null);
        }

        if (inputs.YesterdayHigh < inputs.YesterdayLow
            || inputs.HighTwoDaysAgo < inputs.LowTwoDaysAgo)
        {
            return new(false, "high-low-inverted", null);
        }

        var maxDeviation = IndexUniverse.IsIndex(symbolName) ? 0.22m : 0.35m;
        if (priceAnchor > 0)
        {
            if (!Near(priceAnchor, inputs.TodayOpen, maxDeviation))
            {
                return new(false, "today-open-off-scale", null);
            }

            foreach (var px in new[]
                     {
                         inputs.YesterdayHigh, inputs.YesterdayLow,
                         inputs.HighTwoDaysAgo, inputs.LowTwoDaysAgo,
                     })
            {
                if (!Near(priceAnchor, px, maxDeviation))
                {
                    return new(false, "session-ohlc-off-scale", null);
                }
            }

        }

        var b1 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.B1(inputs.YesterdayHigh, inputs.TodayOpen));
        var b2 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.B2(inputs.HighTwoDaysAgo, inputs.YesterdayHigh));
        var s1 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.S1(inputs.YesterdayLow, inputs.TodayOpen));
        var s2 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.S2(inputs.LowTwoDaysAgo, inputs.YesterdayLow));

        if (b2 + 0.01m < s2)
        {
            return new(false, "b2-below-s2", null);
        }

        if (b1 + 0.01m < s1 && !NiftyZoneFormula.IsTightRange(symbolName, b1, s1, inputs.TodayOpen))
        {
            return new(false, "b1-below-s1", null);
        }

        if (priceAnchor > 0)
        {
            foreach (var line in new[] { b1, b2, s1, s2 })
            {
                if (!Near(priceAnchor, line, maxDeviation + 0.05m))
                {
                    return new(false, "zone-line-off-scale", null);
                }
            }
        }

        return new(true, "ok", inputs);
    }

    public static bool ZonesMatchFormula(string symbolName, ZoneInputs inputs, decimal b2, decimal b1, decimal s, decimal s1, decimal s2)
    {
        var expectedB2 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.B2(inputs.HighTwoDaysAgo, inputs.YesterdayHigh));
        var expectedB1 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.B1(inputs.YesterdayHigh, inputs.TodayOpen));
        var expectedS = NiftyZoneFormula.RoundLine(NiftyZoneFormula.S(inputs.YesterdayHigh, inputs.YesterdayLow, inputs.TodayOpen));
        var expectedS1 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.S1(inputs.YesterdayLow, inputs.TodayOpen));
        var expectedS2 = NiftyZoneFormula.RoundLine(NiftyZoneFormula.S2(inputs.LowTwoDaysAgo, inputs.YesterdayLow));
        return expectedB2 == b2
            && expectedB1 == b1
            && expectedS == s
            && expectedS1 == s1
            && expectedS2 == s2;
    }

    public static string OracleFor(string symbolName) =>
        symbolName.Equals(BseOracleSymbol, StringComparison.OrdinalIgnoreCase)
        || symbolName.Equals("SENSEX", StringComparison.OrdinalIgnoreCase)
            ? BseOracleSymbol
            : NseOracleSymbol;

    private static bool Near(decimal anchor, decimal value, decimal maxDeviation) =>
        value > 0 && Math.Abs(value - anchor) / anchor <= maxDeviation;
}