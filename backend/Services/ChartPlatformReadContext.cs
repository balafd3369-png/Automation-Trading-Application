namespace TradeWithBeast.Services;

/// <summary>Per-request chart read diagnostics for response headers (Day 3).</summary>
public sealed class ChartPlatformReadContext
{
    private static readonly AsyncLocal<ChartPlatformReadContext?> Current = new();

    public static ChartPlatformReadContext? CurrentContext => Current.Value;

    public string Source { get; private init; } = "legacy";
    public int DataAgeSec { get; private init; }

    public static void SetRead(string source, int dataAgeSec) =>
        Current.Value = new ChartPlatformReadContext { Source = source, DataAgeSec = dataAgeSec };

    public static void Clear() => Current.Value = null;
}