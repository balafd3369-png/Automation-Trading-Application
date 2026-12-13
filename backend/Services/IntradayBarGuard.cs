using Microsoft.Extensions.Logging;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>Rejects live or synthetic intraday bars outside NSE cash session / last traded day.</summary>
public static class IntradayBarGuard
{
    public static bool TryValidateBarTime(
        long unixSeconds,
        ILogger? log,
        string source,
        string? symbol = null)
    {
        if (NseCashSession.IsAllowedIntradayBarUnix(unixSeconds))
        {
            return true;
        }

        var ist = TimeZoneInfo.ConvertTime(
            DateTimeOffset.FromUnixTimeSeconds(unixSeconds),
            IndiaStandardTime.Zone);
        log?.LogError(
            "INTRADAY-BAR-REJECT {Source} {Symbol}: bar {TimeIst} (unix {Unix}) outside allowed session (last traded {Last}).",
            source,
            symbol ?? "",
            ist.ToString("yyyy-MM-dd HH:mm:ss"),
            unixSeconds,
            NseCashSession.LastTradedSessionDate());

        return false;
    }

    public static bool TryValidateLiveBar(ChartBar bar, ILogger? log, string source, string? symbol = null) =>
        TryValidateBarTime(bar.Time, log, source, symbol);

    public static ChartBar? RejectLiveMutationIfClosed(ChartBar bar, ILogger? log, string source, string? symbol = null)
    {
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            log?.LogWarning(
                "INTRADAY-BAR-SKIP {Source} {Symbol}: market not in live window; no bar mutation.",
                source,
                symbol ?? "");
            return null;
        }

        return TryValidateLiveBar(bar, log, source, symbol) ? bar : null;
    }
}