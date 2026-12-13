namespace TradeWithBeast.Services;

/// <summary>
/// MCX commodity exchange session: weekdays 09:00–23:30 IST.
/// Energy commodities (NATURALGAS, CRUDEOIL) trade in this window.
/// </summary>
public static class McxTradingSession
{
    private static readonly TimeZoneInfo Ist = IndiaStandardTime.Zone;

    /// <summary>09:00 IST in minutes-from-midnight.</summary>
    public const int SessionOpenMinutes = 9 * 60;

    /// <summary>23:30 IST in minutes-from-midnight (exclusive end).</summary>
    public const int SessionCloseMinutes = 23 * 60 + 30;

    public static DateTimeOffset IstNow() =>
        TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist);

    /// <summary>MCX trades Mon–Fri (no exchange-holiday list maintained; use calendar weekdays only).</summary>
    public static bool IsTradingDay(DateOnly istDate) =>
        istDate.DayOfWeek is not DayOfWeek.Saturday and not DayOfWeek.Sunday;

    /// <summary>True when time is within the MCX trading window on a weekday.</summary>
    public static bool IsLiveIntradayWindow(DateTimeOffset timeIst)
    {
        if (!IsTradingDay(DateOnly.FromDateTime(timeIst.Date)))
        {
            return false;
        }

        var minutes = timeIst.Hour * 60 + timeIst.Minute;
        return minutes >= SessionOpenMinutes && minutes < SessionCloseMinutes;
    }

    public static bool IsLiveIntradayWindowNow() => IsLiveIntradayWindow(IstNow());

    /// <summary>Valid intraday bar: on a weekday, within 09:00–23:30 IST.</summary>
    public static bool IsAllowedIntradayBarUnix(long unixSeconds)
    {
        var ist = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(unixSeconds), Ist);
        var istDate = DateOnly.FromDateTime(ist.Date);
        if (!IsTradingDay(istDate))
        {
            return false;
        }

        var minutes = ist.Hour * 60 + ist.Minute;
        return minutes >= SessionOpenMinutes && minutes < SessionCloseMinutes;
    }
}
