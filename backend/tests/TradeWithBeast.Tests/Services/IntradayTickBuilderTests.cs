using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class IntradayTickBuilderTests
{
    private static readonly DateTime TradingDay = new(2026, 10, 9);

    private static DateTimeOffset IstAt(DateTime local) =>
        new(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), IndiaStandardTime.Zone.GetUtcOffset(local));

    [Fact]
    public void BuildBars_groups_ticks_into_interval_buckets()
    {
        var ist = IndiaStandardTime.Zone;
        var session = TradingDay.AddHours(9).AddMinutes(15);
        var ticks = new List<IntradayTickBuilder.Tick>
        {
            new(new DateTimeOffset(session.AddMinutes(0), ist.GetUtcOffset(session.AddMinutes(0))), 23576m),
            new(new DateTimeOffset(session.AddMinutes(2), ist.GetUtcOffset(session.AddMinutes(2))), 23570m),
            new(new DateTimeOffset(session.AddMinutes(6), ist.GetUtcOffset(session.AddMinutes(6))), 23560m),
            new(new DateTimeOffset(session.AddMinutes(8), ist.GetUtcOffset(session.AddMinutes(8))), 23555m),
        };

        var bars = IntradayTickBuilder.BuildBars(ticks, "5minute", 23580m, IstAt(TradingDay.AddHours(9).AddMinutes(30)));
        Assert.Equal(2, bars.Count);
        Assert.Equal(23580m, bars[0].Open);
        Assert.Equal(23570m, bars[0].Close);
        Assert.Equal(23560m, bars[1].Open);
        Assert.Equal(23555m, bars[1].Close);
    }

    [Fact]
    public void BuildBars_does_not_pin_session_open_on_late_first_bucket()
    {
        var ist = IndiaStandardTime.Zone;
        var late = TradingDay.AddHours(13).AddMinutes(10);
        var t1 = new DateTimeOffset(DateTime.SpecifyKind(late, DateTimeKind.Unspecified), ist.GetUtcOffset(late));
        var t2 = new DateTimeOffset(DateTime.SpecifyKind(late.AddMinutes(3), DateTimeKind.Unspecified), ist.GetUtcOffset(late.AddMinutes(3)));
        var ticks = new List<IntradayTickBuilder.Tick>
        {
            new(t1, 25710m),
            new(t2, 25720m),
        };

        var bars = IntradayTickBuilder.BuildBars(ticks, "5minute", 25368m, IstAt(late.AddMinutes(5)));
        Assert.Single(bars);
        Assert.Equal(25710m, bars[0].Open);
        Assert.NotEqual(25368m, bars[0].Open);
    }

    [Fact]
    public void BootstrapFromOpen_creates_session_path()
    {
        var ist = IndiaStandardTime.Zone;
        var sessionLocal = new DateTime(2026, 10, 9, 11, 0, 0, DateTimeKind.Unspecified);
        var nowUtc = new DateTimeOffset(sessionLocal, ist.GetUtcOffset(sessionLocal));
        var ticks = new List<IntradayTickBuilder.Tick>();
        IntradayTickBuilder.BootstrapFromOpen(ticks, 23576m, 23320m, nowUtc);
        Assert.True(ticks.Count > 10);
        Assert.Equal(23576m, ticks[0].Last);
        Assert.Equal(23320m, ticks[^1].Last);
    }
}
