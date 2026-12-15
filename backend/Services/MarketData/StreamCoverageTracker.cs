namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Records when the live tick stream last had a hole (process start or WebSocket (re)connect).
/// Worker-built candles spanning a hole are partial, so today's session must be re-fetched from broker history
/// once the affected buckets have closed.
/// </summary>
public static class StreamCoverageTracker
{
    private static long _lastGapUtcTicks = DateTimeOffset.UtcNow.UtcTicks;

    public static DateTimeOffset LastGapUtc => new(Interlocked.Read(ref _lastGapUtcTicks), TimeSpan.Zero);

    public static void MarkGap(DateTimeOffset? at = null) =>
        Interlocked.Exchange(ref _lastGapUtcTicks, (at ?? DateTimeOffset.UtcNow).UtcTicks);
}
