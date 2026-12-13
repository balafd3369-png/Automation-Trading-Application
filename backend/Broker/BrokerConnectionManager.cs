namespace TradeWithBeast.Broker;

/// <summary>Routes market data and order execution to the configured broker (Dhan or m.Stock).</summary>
public sealed class BrokerConnectionManager
{
    private readonly DhanOptions _dhan;
    private readonly IBrokerMarketClient _market;
    private readonly IBrokerOrderClient _orders;
    private readonly MStockAuthClient? _mstock;

    public BrokerConnectionManager(
        DhanOptions dhan,
        IBrokerMarketClient market,
        IBrokerOrderClient orders,
        MStockAuthClient? mstock = null)
    {
        _dhan = dhan;
        _market = market;
        _orders = orders;
        _mstock = mstock;
    }

  public bool UsesDhan => _dhan.Enabled && _dhan.ReplaceMStockBroker;

    public IReadOnlyList<BrokerProviderInfo> Providers =>
        UsesDhan
            ?
            [
                new(
                    BrokerIds.Dhan,
                    "Dhan",
                    BrokerAuthKind.AccessToken,
                    ["NSE", "NFO", "BSE", "BFO"]),
            ]
            :
            [
                new(
                    BrokerIds.MStock,
                    "m.Stock",
                    BrokerAuthKind.Otp,
                    ["NSE", "NFO", "BSE", "BFO"]),
            ];

    public string? ActiveProviderId =>
        HasSession ? (UsesDhan ? BrokerIds.Dhan : BrokerIds.MStock) : null;

    public bool HasSession => _market.HasSession;

    public IBrokerMarketClient Market => _market;

    public IBrokerOrderClient Orders => _orders;

    public string ActiveDisplayName => HasSession ? _market.DisplayName : "broker";

    public void SetActiveProvider(string providerId)
    {
        if (UsesDhan)
        {
            if (!string.Equals(providerId, BrokerIds.Dhan, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException($"Dhan-only mode (got '{providerId}').", nameof(providerId));
            }

            return;
        }

        if (!string.Equals(providerId, BrokerIds.MStock, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Only m.Stock is supported (got '{providerId}').", nameof(providerId));
        }
    }

    public void OnMStockSessionEstablished()
    {
    }

    public void ClearActiveSession()
    {
        if (!UsesDhan)
        {
            _mstock?.ClearSession();
        }
    }

    public void AlignActiveProviderWithSession()
    {
    }
}
