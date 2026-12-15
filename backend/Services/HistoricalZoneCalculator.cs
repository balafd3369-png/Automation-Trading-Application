using TradeWithBeast.Formulas;
using TradeWithBeast.Models;
using TradeWithBeast.Services.MarketData;

namespace TradeWithBeast.Services;

public static class HistoricalZoneCalculator
{
    public static HistoricalZoneResponse? Build(
        string symbol,
        DateOnly tradeDate,
        IReadOnlyList<StoredSessionOhlc> sessions)
    {
        if (sessions.Count < 3 || sessions[^1].TradeDate != tradeDate)
        {
            return null;
        }

        var twoDaysAgo = sessions[^3];
        var previous = sessions[^2];
        var selected = sessions[^1];
        var completed = new[]
        {
            new ZoneOhlcConsistency.SessionDay(
                twoDaysAgo.TradeDate, twoDaysAgo.High, twoDaysAgo.Low, twoDaysAgo.Close, twoDaysAgo.Open),
            new ZoneOhlcConsistency.SessionDay(
                previous.TradeDate, previous.High, previous.Low, previous.Close, previous.Open),
        };
        var inputs = ZoneOhlcConsistency.BuildFromSessions(completed, selected.Open, tradeDate, "timescale");
        var verified = ZoneOhlcConsistency.Verify(symbol, inputs, selected.Open);
        if (!verified.Ok || verified.Inputs is null)
        {
            return null;
        }

        inputs = verified.Inputs;
        return new HistoricalZoneResponse(
            symbol.Trim().ToUpperInvariant(),
            tradeDate,
            inputs.TodayOpen,
            previous.TradeDate,
            twoDaysAgo.TradeDate,
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.B2(inputs.HighTwoDaysAgo, inputs.YesterdayHigh)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.B1(inputs.YesterdayHigh, inputs.TodayOpen)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.S(inputs.YesterdayHigh, inputs.YesterdayLow, inputs.TodayOpen)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.S1(inputs.YesterdayLow, inputs.TodayOpen)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.S2(inputs.LowTwoDaysAgo, inputs.YesterdayLow)),
            "timescale");
    }
}
