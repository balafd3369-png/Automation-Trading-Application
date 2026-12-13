namespace TradeWithBeast.Broker;

/// <summary>Bumped when m.Stock access token is stored or cleared — worker must reconnect WS with new query token.</summary>
public sealed class MStockSessionSignal
{
    private int _version;

    public int Version => Volatile.Read(ref _version);

    public void Bump() => Interlocked.Increment(ref _version);
}