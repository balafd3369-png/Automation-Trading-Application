namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Npgsql <c>timestamptz</c> write path: bind <see cref="DateTime"/> with <see cref="DateTimeKind.Utc"/>
/// (Npgsql rejects <see cref="DateTimeOffset"/> with non-zero offset; some builds reject DateTimeOffset entirely on write).
/// </summary>
public static class PlatformCandleTimestamp
{
    public static DateTime ToPostgresTimestamptz(DateTimeOffset barTime) =>
        DateTime.SpecifyKind(barTime.UtcDateTime, DateTimeKind.Utc);
}