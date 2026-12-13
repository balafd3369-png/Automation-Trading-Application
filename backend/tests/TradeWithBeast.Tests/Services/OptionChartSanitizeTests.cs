using TradeWithBeast.Models;
using TradeWithBeast.Services;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class OptionChartSanitizeTests
{
    [Fact]
    public void SanitizeIntraday_uses_option_last_not_underlying_index_scale()
    {
        var bars = new List<ChartBar>
        {
            new(1_700_000_000, 120m, 125m, 118m, 122m),
        };

        var sanitized = ChartBarSanitizer.SanitizeIntraday(bars, "5minute", liveLast: 128m);

        Assert.Single(sanitized);
        Assert.Equal(128m, sanitized[0].Close);
        Assert.True(sanitized[0].Close < 500m);
    }

    [Fact]
    public void TrimIntradayHistoryToLiveAnchor_keeps_full_today_when_morning_premium_differs_from_ltp()
    {
        var today = NseCashSession.IstToday();
        var open = new DateTimeOffset(today.ToDateTime(new TimeOnly(9, 15)), TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var afternoon = new DateTimeOffset(today.ToDateTime(new TimeOnly(14, 30)), TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var bars = new List<ChartBar>
        {
            new(open, 130m, 135m, 128m, 132m),
            new(afternoon, 95m, 100m, 92m, 96.75m),
        };

        var trimmed = ChartBarSanitizer.TrimIntradayHistoryToLiveAnchor(bars, 96.75m, 0.12m);

        Assert.Equal(2, trimmed.Count);
        Assert.Equal(open, trimmed[0].Time);
    }
}
