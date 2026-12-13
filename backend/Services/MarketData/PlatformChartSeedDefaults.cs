namespace TradeWithBeast.Services.MarketData;

/// <summary>Deterministic Day 3 platform seed (indices × 1m / 5m / 15m).</summary>
public static class PlatformChartSeedDefaults
{
    private static readonly (string Symbol, decimal Anchor)[] Symbols =
    [
        ("NIFTY", 25800.6m),
        ("BANKNIFTY", 64635.2m),
        ("FINNIFTY", 28871.2m),
        ("MIDCPNIFTY", 13085.4m),
    ];

    private static readonly (string Interval, int Minutes)[] Intervals =
    [
        ("minute", 1),
        ("5minute", 5),
        ("15minute", 15),
    ];

    public static IReadOnlyList<PlatformCandleRow> BuildAll()
    {
        var list = new List<PlatformCandleRow>();
        var sessionOpen = new DateTimeOffset(2026, 11, 21, 3, 45, 0, TimeSpan.Zero);
        foreach (var (symbol, anchor) in Symbols)
        {
            foreach (var (interval, stepMin) in Intervals)
            {
                list.AddRange(BuildSeries(symbol, interval, stepMin, anchor, sessionOpen, barCount: 24));
            }
        }

        return list;
    }

    private static IEnumerable<PlatformCandleRow> BuildSeries(
        string symbol,
        string interval,
        int stepMinutes,
        decimal anchor,
        DateTimeOffset sessionOpen,
        int barCount)
    {
        for (var i = 0; i < barCount; i++)
        {
            var t = sessionOpen.AddMinutes(i * stepMinutes);
            var open = anchor + (i * 0.4m) - 2m;
            var close = open + 0.6m;
            var high = Math.Max(open, close) + 0.3m;
            var low = Math.Min(open, close) - 0.3m;
            yield return new PlatformCandleRow(symbol, interval, t, open, high, low, close, Volume: 1000 + i, Source: "seed");
        }
    }
}