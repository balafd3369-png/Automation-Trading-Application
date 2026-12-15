using System.Collections.Concurrent;

namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Detects a WebSocket feed that has fallen behind the exchange. While the stream owns a symbol's price,
/// REST quotes are ignored; if REST keeps disagreeing with the stream, the stream is presumed stale and
/// REST takes over until the two agree again.
/// </summary>
public sealed class StreamDriftGuard
{
    public static readonly decimal DivergenceFraction = 0.002m;
    public static readonly TimeSpan SustainedFor = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DistrustFor = TimeSpan.FromSeconds(60);

    private readonly ConcurrentDictionary<string, DateTimeOffset> _divergingSince = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _distrustedUntil = new(StringComparer.OrdinalIgnoreCase);

    public static bool Diverges(decimal a, decimal b) =>
        a > 0 && b > 0 && Math.Abs(a - b) / b > DivergenceFraction;

    /// <summary>Feeds a REST quote seen while the stream owned the price. Returns true when REST should replace it.</summary>
    public bool ObserveRestWhileStreamOwns(string name, decimal streamLast, decimal restLast, DateTimeOffset now)
    {
        if (IsDistrusted(name, now))
        {
            return true;
        }

        if (!Diverges(restLast, streamLast))
        {
            _divergingSince.TryRemove(name, out _);
            return false;
        }

        var since = _divergingSince.GetOrAdd(name, now);
        if (now - since < SustainedFor)
        {
            return false;
        }

        _divergingSince.TryRemove(name, out _);
        _distrustedUntil[name] = now + DistrustFor;
        return true;
    }

    public bool IsDistrusted(string name, DateTimeOffset now)
    {
        if (!_distrustedUntil.TryGetValue(name, out var until))
        {
            return false;
        }

        if (now < until)
        {
            return true;
        }

        _distrustedUntil.TryRemove(name, out _);
        return false;
    }

    /// <summary>While distrusted, a stream tick far from the REST-sourced price is a replayed stale value.</summary>
    public bool ShouldDropStreamTick(string name, decimal tickLast, decimal currentLast, DateTimeOffset now) =>
        IsDistrusted(name, now) && Diverges(tickLast, currentLast);
}
