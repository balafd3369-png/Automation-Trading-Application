namespace TradeWithBeast.Configuration;

/// <summary>Per-IP fixed-window rate limits for public and authenticated HTTP endpoints.</summary>
public sealed class RateLimitOptions
{
    public const string Section = "RateLimiting";

    public bool Enabled { get; set; } = true;

    public int AuthPermitLimit { get; set; } = 20;
    public int AuthWindowSeconds { get; set; } = 60;

    public int ApiPermitLimit { get; set; } = 300;
    public int ApiWindowSeconds { get; set; } = 60;

    public int SignalRPermitLimit { get; set; } = 60;
    public int SignalRWindowSeconds { get; set; } = 60;
}