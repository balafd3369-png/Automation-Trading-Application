namespace TradeWithBeast.Models;

/// <summary>
/// Platform-wide feature flags. Additive only — defaults preserve legacy behavior.
/// </summary>
public sealed class TradingPlatformOptions
{
    public const string Section = "TradingPlatform";

    /// <summary>
    /// When false (default), live broker routing rejects FUTURE legs. Paper and signals unchanged.
    /// </summary>
    public bool FuturesEnabled { get; set; }

    /// <summary>
    /// Paper margin for futures and short options on indices, as % of contract value, used when the
    /// broker margin calculator is unavailable (not logged in or call failed).
    /// </summary>
    public decimal PaperIndexMarginPercent { get; set; } = 12m;

    /// <summary>Same as <see cref="PaperIndexMarginPercent"/> for stock F&amp;O.</summary>
    public decimal PaperStockMarginPercent { get; set; } = 20m;
}
