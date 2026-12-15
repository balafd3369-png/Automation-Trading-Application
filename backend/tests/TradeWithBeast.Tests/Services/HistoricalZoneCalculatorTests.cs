using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public class HistoricalZoneCalculatorTests
{
    [Fact]
    public void Builds_zones_from_selected_session_and_two_prior_trading_sessions()
    {
        var sessions = new[]
        {
            new StoredSessionOhlc(new DateOnly(2026, 12, 10), 25600m, 26015.65m, 25456.00m, 25800m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 11), 25590.35m, 25953.90m, 25549.90m, 25900m),
            // Monday follows Friday: calculation must use ordered sessions, not calendar subtraction.
            new StoredSessionOhlc(new DateOnly(2026, 12, 14), 25989.15m, 26046.40m, 25798.35m, 25950m),
        };

        var result = HistoricalZoneCalculator.Build("nifty", new DateOnly(2026, 12, 14), sessions);

        Assert.NotNull(result);
        Assert.Equal("NIFTY", result.Name);
        Assert.Equal(new DateOnly(2026, 12, 11), result.PreviousTradeDate);
        Assert.Equal(new DateOnly(2026, 12, 10), result.TwoDaysAgoTradeDate);
        Assert.Equal(25984.78m, result.B2);
        Assert.Equal(25971.53m, result.B1);
        Assert.Equal(25830.98m, result.S);
        Assert.Equal(25769.53m, result.S1);
        Assert.Equal(25502.95m, result.S2);
    }

    [Fact]
    public void Returns_null_when_selected_trade_date_has_no_stored_session()
    {
        var sessions = new[]
        {
            new StoredSessionOhlc(new DateOnly(2026, 12, 9), 1m, 2m, 1m, 2m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 10), 1m, 2m, 1m, 2m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 11), 1m, 2m, 1m, 2m),
        };

        Assert.Null(HistoricalZoneCalculator.Build("NIFTY", new DateOnly(2026, 12, 12), sessions));
    }

    [Fact]
    public void Returns_null_for_invalid_completed_session_ohlc()
    {
        var sessions = new[]
        {
            new StoredSessionOhlc(new DateOnly(2026, 12, 10), 100m, 90m, 110m, 100m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 11), 100m, 105m, 95m, 100m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 14), 100m, 105m, 95m, 100m),
        };

        Assert.Null(HistoricalZoneCalculator.Build("NIFTY", new DateOnly(2026, 12, 14), sessions));
    }

    [Fact]
    public void Returns_null_with_fewer_than_three_sessions()
    {
        var sessions = new[]
        {
            new StoredSessionOhlc(new DateOnly(2026, 12, 11), 100m, 105m, 95m, 100m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 14), 100m, 105m, 95m, 100m),
        };

        Assert.Null(HistoricalZoneCalculator.Build("NIFTY", new DateOnly(2026, 12, 14), sessions));
    }
}
