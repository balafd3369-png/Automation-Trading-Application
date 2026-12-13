using TradeWithBeast.Models;

namespace TradeWithBeast.Services.MarketData;

/// <summary>Attaches verified Sabo zones from the board snapshot to Platform chart payloads (Phase 1B.1 Task 2).</summary>
public static class PlatformChartZoneMerger
{
    public static ChartResponse MergeBoardZones(ChartResponse chart, MockMarketService market) =>
        MergeBoardZones(chart, market.Snapshot());

    public static ChartResponse MergeBoardZones(ChartResponse chart, BoardResponse board)
    {
        var row = board.Symbols.FirstOrDefault(s =>
            s.Name.Equals(chart.Name, StringComparison.OrdinalIgnoreCase));
        if (row is null || !HasVerifiedZoneLadder(row))
        {
            return chart;
        }

        return chart with
        {
            B2 = row.B2,
            B1 = row.B1,
            S = row.S,
            S1 = row.S1,
            S2 = row.S2,
        };
    }

    private static bool HasVerifiedZoneLadder(SymbolSnapshot row) =>
        row.ZonesVerified
        && row.B1 > 0
        && row.B2 > 0
        && row.S1 > 0
        && row.S2 > 0;
}