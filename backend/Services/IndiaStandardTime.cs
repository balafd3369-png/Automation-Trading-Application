namespace TradeWithBeast.Services;

/// <summary>
/// IST for Windows ("India Standard Time") and Linux (IANA "Asia/Kolkata").
/// </summary>
public static class IndiaStandardTime
{
    private static readonly Lazy<TimeZoneInfo> Lazy = new(Resolve);

    public static TimeZoneInfo Zone => Lazy.Value;

    private static TimeZoneInfo Resolve()
    {
        foreach (var id in new[] { "India Standard Time", "Asia/Kolkata" })
        {
            try
            {
                return TimeZoneInfo.FindSystemTimeZoneById(id);
            }
            catch (TimeZoneNotFoundException)
            {
            }
            catch (InvalidTimeZoneException)
            {
            }
        }

        throw new TimeZoneNotFoundException(
            "Neither 'India Standard Time' nor 'Asia/Kolkata' was found on this host.");
    }
}