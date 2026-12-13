using TradeWithBeast.Services;
using static TradeWithBeast.Services.ZoneOhlcConsistency;

namespace TradeWithBeast.Tests.Services;

public sealed class ZoneOhlcConsistencyTests
{
    [Fact]
    public void ResolveZoneTradeContext_on_non_trading_day_uses_last_session_open()
    {
        var fri = new SessionDay(
            new DateOnly(2026, 11, 21),
            High: 26000,
            Low: 25700,
            Close: 25850,
            Open: 25780);
        var thu = new SessionDay(
            new DateOnly(2026, 11, 20),
            High: 25900,
            Low: 25650,
            Close: 25720,
            Open: 25680);
        var completed = new List<SessionDay> { thu, fri };
        var sunday = new DateOnly(2026, 11, 22);

        var (tradeDate, todayOpen) = ResolveZoneTradeContext(sunday, completed, 0, null);

        Assert.Equal(NseCashSession.LastTradedSessionDate(), tradeDate);
        Assert.Equal(25780m, todayOpen);
    }

    [Fact]
    public void Verify_succeeds_when_today_open_from_last_session_on_weekend()
    {
        var inputs = new ZoneInputs(
            TodayOpen: 25780,
            YesterdayHigh: 26000,
            YesterdayLow: 25700,
            HighTwoDaysAgo: 25900,
            LowTwoDaysAgo: 25650,
            PreviousClose: 25850,
            Source: SourceDhan,
            VerifiedForTradeDate: new DateOnly(2026, 11, 21));

        var result = Verify("NIFTY", inputs, 25800);
        Assert.True(result.Ok, result.Reason);
    }
}