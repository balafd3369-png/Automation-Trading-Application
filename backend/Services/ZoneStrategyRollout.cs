namespace TradeWithBeast.Services;

/// <summary>
/// Phased rollout: monitor signals in paper first, then auto-execute only where 90d backtest qualifies.
/// Live broker auto remains off until paper P&amp;L is verified over weeks/months (see LiveTradingNote).
/// </summary>
public static class ZoneStrategyRollout
{
    public const string PhaseMonitor = "monitor";
    public const string PhasePaperAuto = "paper_auto";
    public const string PhaseLiveBlocked = "live_blocked";

    public sealed record Row(
        string StrategyCode,
        string StrategyLabel,
        string Index,
        string Phase,
        string Reason);

    public sealed record Snapshot(
        string PolicyVersion,
        int LookbackDays,
        decimal MinWinRatePercent,
        int MinSamples,
        string LiveTradingNote,
        IReadOnlyList<Row> Rows);

    private static readonly (string Pattern, string Label)[] ZonePatterns =
    [
        (ZoneBoardPattern.B1BreakLong, "B1 break → B2"),
        (ZoneBoardPattern.S1BreakShort, "S1 break → S2"),
        (ZoneBoardPattern.S2BounceLong, "S2 bounce → B1"),
    ];

    /// <summary>
    /// Paper auto-execute gates. All zone patterns run paper auto on every zone index (Dec 2026, owner request)
    /// so S2 bounce and BANKNIFTY/FINNIFTY S1 break build a paper track record.
    /// </summary>
    private static string PhaseFor(string pattern, string index) =>
        ZoneBoardLiveScope.IsZoneCsvStrategy(pattern) && ZoneBoardLiveScope.IsZoneIndex(index)
            ? PhasePaperAuto
            : PhaseMonitor;

    /// <summary>
    /// Live zone auto stays on the original 90d-backtest-qualified set; paper-only promotions must prove themselves first.
    /// </summary>
    private static bool BacktestQualifiedForLive(string pattern, string index) =>
        pattern switch
        {
            ZoneBoardPattern.B1BreakLong => index is "NIFTY" or "BANKNIFTY" or "FINNIFTY" or "SENSEX",
            ZoneBoardPattern.S1BreakShort => index is "NIFTY" or "SENSEX",
            _ => false,
        };

    private static string ReasonFor(string pattern, string index, string phase)
    {
        if (phase != PhasePaperAuto)
        {
            return "Monitor phase: log decisions, no auto entry until promoted.";
        }

        if (!BacktestQualifiedForLive(pattern, index))
        {
            return pattern == ZoneBoardPattern.S2BounceLong
                ? "Paper auto enabled to build a track record (90d backtest had too few setups); live auto stays off."
                : "Paper auto enabled to build a track record (90d backtest was weak); live auto stays off.";
        }

        if (pattern == ZoneBoardPattern.B1BreakLong && index == "NIFTY")
        {
            return "B1 break with board breadth gate (buying≥5, ratio≥1.25); paper auto enabled.";
        }

        return "90d backtest: win rate and samples meet threshold; paper auto-admit enabled.";
    }

    public static bool AllowLiveAutoExecute(string strategyCode, string underlying) =>
        BacktestQualifiedForLive(strategyCode, underlying.ToUpperInvariant());

    public static string GetPhase(string strategyCode, string index) =>
        PhaseFor(strategyCode, index.ToUpperInvariant());

    public static bool AllowPaperAutoExecute(string strategyCode, string underlying)
    {
        if (!ZoneBoardLiveScope.IsZoneCsvStrategy(strategyCode))
        {
            return true;
        }

        if (!ZoneBoardLiveScope.IsZoneIndex(underlying))
        {
            return false;
        }

        return GetPhase(strategyCode, underlying) == PhasePaperAuto;
    }

    public static Snapshot BuildSnapshot()
    {
        var rows = new List<Row>();
        foreach (var (pattern, label) in ZonePatterns)
        {
            foreach (var index in ZoneBoardLiveScope.Indices)
            {
                var phase = PhaseFor(pattern, index);
                rows.Add(new Row(
                    pattern,
                    label,
                    index,
                    phase,
                    ReasonFor(pattern, index, phase)));
            }
        }

        return new(
            "2026-12-zone-paper-all-v2",
            90,
            ZoneBoardPattern.MinWinRateToRecommend,
            ZoneBoardPattern.MinBacktestSamples,
            "Live broker auto for zone strategies stays disabled until paper auto shows stable profit over your review period.",
            rows);
    }
}
