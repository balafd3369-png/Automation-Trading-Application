using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class ChartSessionCompletenessTests
{
    [Theory]
    [InlineData("5minute", 75)]
    [InlineData("minute", 375)]
    [InlineData("15minute", 25)]
    public void ExpectedBarsForCompleteCashSession_matches_nse_session(string interval, int expected)
    {
        Assert.Equal(expected, ChartSessionCompleteness.ExpectedBarsForCompleteCashSession(interval));
    }

    [Fact]
    public void Evaluate_nifty_partial_session_fails()
    {
        var session = new DateOnly(2026, 11, 23);
        var result = ChartSessionCompleteness.Evaluate("NIFTY", "5minute", session, actualBars: 5);
        Assert.Equal(75, result.ExpectedBars);
        Assert.Equal(5, result.ActualBars);
        Assert.Equal(ChartCompletenessVerdict.Fail, result.Verdict);
        Assert.False(ChartSessionCompleteness.PlatformChartTrusted(result.Verdict));
    }

    [Fact]
    public void Evaluate_nifty_full_session_passes()
    {
        var session = new DateOnly(2026, 11, 20);
        var result = ChartSessionCompleteness.Evaluate("NIFTY", "5minute", session, actualBars: 75);
        Assert.Equal(ChartCompletenessVerdict.Pass, result.Verdict);
        Assert.True(ChartSessionCompleteness.PlatformChartTrusted(result.Verdict));
    }

    [Fact]
    public void Evaluate_warn_band_at_85_percent()
    {
        var session = new DateOnly(2026, 11, 23);
        var actual = (int)(75 * 0.85m);
        var result = ChartSessionCompleteness.Evaluate("NIFTY", "5minute", session, actual);
        Assert.Equal(ChartCompletenessVerdict.Warn, result.Verdict);
        Assert.False(ChartSessionCompleteness.PlatformChartTrusted(result.Verdict));
    }

    [Theory]
    [InlineData(1611, 23, true)]
    [InlineData(79, 2, false)]
    [InlineData(200, 1, false)]
    public void HasMultiDayHistoricalDepth_threshold(int total, int days, bool expected)
    {
        Assert.Equal(expected, ChartSessionCompleteness.HasMultiDayHistoricalDepth(total, days));
    }
}