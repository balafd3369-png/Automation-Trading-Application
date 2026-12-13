namespace TradeWithBeast.Services;

/// <summary>Tracks recent Dhan live feed WebSocket ticks.</summary>
public sealed class DhanMarketDataWebSocketHealth
{
    private long _lastTickUnixMs;
    private volatile bool _connected;

    public void RecordTick()
    {
        Interlocked.Exchange(ref _lastTickUnixMs, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public void SetConnected(bool connected) => _connected = connected;

    public void Clear()
    {
        Interlocked.Exchange(ref _lastTickUnixMs, 0);
        _connected = false;
    }

    public bool IsConnected => _connected;

    public bool ReceivedWithin(TimeSpan window)
    {
        var last = Interlocked.Read(ref _lastTickUnixMs);
        if (last <= 0)
        {
            return false;
        }

        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - last <= (long)window.TotalMilliseconds;
    }

    public bool IsHealthy(TimeSpan window) => _connected && ReceivedWithin(window);
}