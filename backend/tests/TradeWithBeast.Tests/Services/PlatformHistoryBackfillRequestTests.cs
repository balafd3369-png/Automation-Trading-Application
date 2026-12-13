using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class PlatformHistoryBackfillRequestTests
{
    [Fact]
    public void ParseRequest_defaults_to_NIFTY_5minute_30_days()
    {
        var request = PlatformHistoryBackfillRunner.ParseRequest(["--backfill-platform-history"]);
        Assert.Equal("NIFTY", request.Symbol);
        Assert.Equal("5minute", request.Interval);
        Assert.Equal(30, request.LookbackCalendarDays);
        Assert.True(request.ClearSyntheticBeforeWarm);
    }

    [Theory]
    [InlineData("5m", "5minute")]
    [InlineData("5minute", "5minute")]
    public void NormalizeInterval_maps_aliases(string input, string expected)
    {
        Assert.Equal(expected, PlatformHistoryBackfillService.NormalizeInterval(input));
    }
}