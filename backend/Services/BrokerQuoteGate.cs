using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>
/// Central guard: broker LTP/OHLC must pass session + deviation rules before mutating board/chart state.
/// </summary>
public static class BrokerQuoteGate
{
    private const decimal MaxIndexDeviation = 0.035m;
    private const decimal MaxStockDeviation = 0.12m;
    private const decimal MaxIntradayBarJump = 0.09m;

    public enum RejectReason
    {
        None,
        InvalidPrice,
        OffSession,
        NonTradingDay,
        DeviationFromAnchor,
    }

    public readonly record struct LastPriceDecision(bool Accept, RejectReason Reason, decimal Anchor);

    public static LastPriceDecision EvaluateLastPrice(
        string symbolName,
        decimal incomingLast,
        decimal storedLast,
        decimal todayOpen,
        decimal previousClose)
    {
        if (incomingLast <= 0)
        {
            return new(false, RejectReason.InvalidPrice, 0);
        }

        if (!NseCashSession.IsTradingDay(NseCashSession.IstToday()))
        {
            return new(false, RejectReason.NonTradingDay, ResolveAnchor(storedLast, todayOpen, previousClose));
        }

        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return new(false, RejectReason.OffSession, ResolveAnchor(storedLast, todayOpen, previousClose));
        }

        var openForAnchor = SanitizeTodayOpenForAnchor(symbolName, todayOpen, previousClose, storedLast);
        var anchor = ResolveAnchor(storedLast, openForAnchor, previousClose, incomingLast);
        if (anchor > 0)
        {
            var deviation = Math.Abs(incomingLast - anchor) / anchor;
            var max = IndexUniverse.IsIndex(symbolName) ? MaxIndexDeviation : MaxStockDeviation;
            if (deviation > max)
            {
                // Stored Last can be a stale catalog seed (mock-board.json); a broker previous close is the safer anchor.
                if (previousClose > 0)
                {
                    var vsPrev = Math.Abs(incomingLast - previousClose) / previousClose;
                    if (vsPrev <= max)
                    {
                        return new(true, RejectReason.None, previousClose);
                    }
                }

                return new(false, RejectReason.DeviationFromAnchor, anchor);
            }
        }

        return new(true, RejectReason.None, anchor);
    }

    /// <summary>
    /// Broker index quotes sometimes ship a stale/wrong session open (e.g. SENSEX open 76k while LTP ~81k).
    /// Using that open as the deviation anchor rejects every live tick and freezes non-NIFTY charts.
    /// </summary>
    internal static decimal SanitizeTodayOpenForAnchor(
        string symbolName,
        decimal todayOpen,
        decimal previousClose,
        decimal storedLast)
    {
        if (!IndexUniverse.IsIndex(symbolName) || todayOpen <= 0)
        {
            return todayOpen;
        }

        var reference = storedLast > 0 ? storedLast : previousClose;
        if (reference <= 0)
        {
            return todayOpen;
        }

        if (Math.Abs(todayOpen - reference) / reference > MaxIndexDeviation * 2)
        {
            return 0;
        }

        return todayOpen;
    }

    public static bool ShouldApplyTodayOpen(
        string symbolName,
        decimal incomingOpen,
        decimal storedLast,
        decimal todayOpen,
        decimal previousClose)
    {
        if (incomingOpen <= 0)
        {
            return false;
        }

        if (!NseCashSession.IsLiveIntradayWindowNow() || !NseCashSession.IsTradingDay(NseCashSession.IstToday()))
        {
            return false;
        }

        var openForAnchor = SanitizeTodayOpenForAnchor(symbolName, todayOpen, previousClose, storedLast);
        var anchor = ResolveAnchor(storedLast, openForAnchor, previousClose, incomingOpen);
        if (anchor <= 0)
        {
            return true;
        }

        var deviation = Math.Abs(incomingOpen - anchor) / anchor;
        var max = IndexUniverse.IsIndex(symbolName) ? MaxIndexDeviation : MaxStockDeviation;
        return deviation <= max;
    }

    /// <summary>Drop corrupt historical bars (bad broker chunks) before they reach the chart API.</summary>
    public static List<ChartBar> FilterBrokerIntradayBars(
        IReadOnlyList<ChartBar> bars,
        string interval,
        bool dhanFaithful = false)
    {
        if (bars.Count == 0)
        {
            return [];
        }

        var ordered = bars.OrderBy(b => b.Time).ToList();
        var clean = new List<ChartBar>(ordered.Count);
        decimal? priorClose = null;
        foreach (var bar in ordered)
        {
            var row = dhanFaithful ? bar : ChartBarSanitizer.ClampWicks(bar, interval);
            if (!IsBarPlausible(row, priorClose, dhanFaithful))
            {
                continue;
            }

            clean.Add(row);
            priorClose = row.Close;
        }

        return clean;
    }

    private static bool IsBarPlausible(ChartBar bar, decimal? priorClose, bool dhanFaithful = false)
    {
        if (bar.Open <= 0 || bar.Close <= 0 || bar.High < bar.Low)
        {
            return false;
        }

        if (dhanFaithful || priorClose is null or <= 0)
        {
            return true;
        }

        var jump = Math.Abs(bar.Open - priorClose.Value) / priorClose.Value;
        var closeJump = Math.Abs(bar.Close - priorClose.Value) / priorClose.Value;
        return jump <= MaxIntradayBarJump && closeJump <= MaxIntradayBarJump;
    }

    private static decimal ResolveAnchor(
        decimal storedLast,
        decimal todayOpen,
        decimal previousClose,
        decimal incomingFallback = 0)
    {
        if (storedLast > 0)
        {
            return storedLast;
        }

        if (todayOpen > 0)
        {
            return todayOpen;
        }

        if (previousClose > 0)
        {
            return previousClose;
        }

        return incomingFallback;
    }
}
