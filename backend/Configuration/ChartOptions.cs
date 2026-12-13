namespace TradeWithBeast.Configuration;

public sealed class ChartOptions
{
    public const string SectionName = "Chart";

    /// <summary>Legacy = current Dhan/broker path. Platform = Redis/Timescale (Day 3+).</summary>
    public string DataPlane { get; set; } = "Legacy";

    /// <summary>Redis (StackExchange.Redis). Required for Platform reads when caching.</summary>
    public string? RedisConnection { get; set; }

    /// <summary>Timescale/PostgreSQL. Required for Platform reads.</summary>
    public string? TimescaleConnection { get; set; }

    /// <summary>Read-through Redis TTL for chart series keys.</summary>
    public int RedisChartTtlSeconds { get; set; } = 60;

    /// <summary>Hosted <c>MarketDataWorker</c> (m.Stock → Timescale + Redis preload).</summary>
    public bool PlatformWorkerEnabled { get; set; }

    /// <summary>Off-session synthetic ticks for Agent C when cash market is closed (dev/verify only).</summary>
    public bool PlatformWorkerDemoTicks { get; set; }

    /// <summary>Phase 1D.1 — route equity m.Stock ticks through <c>PlatformCandlePipeline</c> (default off).</summary>
    public bool PlatformEquityLiveEnabled { get; set; }

    /// <summary>Cap staged rollout: first N names in <c>IndexUniverse.Equities</c> (default 65).</summary>
    public int PlatformEquityLiveMaxSymbols { get; set; } = 65;

    /// <summary>Enable MCX commodity live ticks through Platform pipeline (Phase 1D.1 MCX extension).</summary>
    public bool PlatformCommodityLiveEnabled { get; set; }

    /// <summary>
    /// MCX NATURALGAS active front-month contract instrument token from m.Stock scrip master.
    /// Must be updated monthly when the active contract rolls over. Set to 0 to disable.
    /// </summary>
    public int McxNaturalGasToken { get; set; }

    public bool IsPlatformDataPlane =>
        string.Equals(DataPlane, "Platform", StringComparison.OrdinalIgnoreCase);
}