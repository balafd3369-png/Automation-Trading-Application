using TradeWithBeast.Models;
using TradeWithBeast.Services.MarketData;

namespace TradeWithBeast.Tests.Services;

public sealed class PlatformChartZoneMergerTests
{
    [Fact]
    public void MergeBoardZones_copies_verified_ladder_from_board()
    {
        var chart = new ChartResponse(
            "RELIANCE",
            [new ChartBar(1, 100, 101, 99, 100)],
            100,
            0,
            0,
            0,
            0,
            0,
            ChartSource.Platform);

        var board = new BoardResponse(
            new BoardCounts(0, 0, 0),
            [
                new SymbolSnapshot(
                    "RELIANCE",
                    2988,
                    3320,
                    3368,
                    3310,
                    3380,
                    3280,
                    3368.20m,
                    3352.12m,
                    3336.16m,
                    3319.84m,
                    3296.69m,
                    "SELLING",
                    false,
                    2980,
                    ZonesVerified: true,
                    ZoneSource: "dhan-daily"),
            ],
            DateTimeOffset.UtcNow,
            "test");

        var merged = PlatformChartZoneMerger.MergeBoardZones(chart, board);

        Assert.Equal(3368.20m, merged.B2);
        Assert.Equal(3352.12m, merged.B1);
        Assert.Equal(3319.84m, merged.S1);
        Assert.Equal(3296.69m, merged.S2);
        Assert.Equal(3336.16m, merged.S);
        Assert.Equal(ChartSource.Platform, merged.ChartSource);
    }

    [Fact]
    public void MergeBoardZones_leaves_zeros_when_board_unverified()
    {
        var chart = new ChartResponse("UNKNOWN", [], 0, 0, 0, 0, 0, 0, ChartSource.Platform);
        var board = new BoardResponse(new BoardCounts(0, 0, 0), [], DateTimeOffset.UtcNow, "test");
        var merged = PlatformChartZoneMerger.MergeBoardZones(chart, board);
        Assert.Equal(0, merged.B1);
    }
}