using TradeWithBeast.Broker;

namespace TradeWithBeast.Tests.Broker;

public sealed class BrokerConnectionManagerDhanTests
{
    [Fact]
    public void Dhan_only_mode_lists_dhan_provider()
    {
        var manager = BrokerConnectionTestKit.Connect(new StubMarket(), new StubOrders(), dhanOnly: true);
        Assert.True(manager.UsesDhan);
        Assert.Single(manager.Providers);
        Assert.Equal(BrokerIds.Dhan, manager.Providers[0].Id);
        Assert.Equal(BrokerAuthKind.AccessToken, manager.Providers[0].AuthKind);
    }

    [Fact]
    public void Mstock_legacy_mode_lists_mstock_provider()
    {
        var manager = BrokerConnectionTestKit.Connect(new StubMarket(), new StubOrders());
        Assert.False(manager.UsesDhan);
        Assert.Equal(BrokerIds.MStock, manager.Providers[0].Id);
    }

    private sealed class StubMarket : IBrokerMarketClient
    {
        public string ProviderId => BrokerIds.Dhan;
        public string DisplayName => "Dhan";
        public bool HasSession => true;
        public void ClearSession() { }
        public Task<IReadOnlyDictionary<string, QuoteSnap>> GetOhlcAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, QuoteSnap>>(new Dictionary<string, QuoteSnap>());
        public Task<IReadOnlyDictionary<string, decimal>> GetLtpAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, decimal>>(new Dictionary<string, decimal>());
        public Task<IReadOnlyDictionary<string, decimal>> GetLtpForBoardNamesAsync(IReadOnlyList<string> boardNames, CancellationToken ct) =>
            Task.FromResult<IReadOnlyDictionary<string, decimal>>(new Dictionary<string, decimal>());
        public Task<QuoteSnap?> GetBoardQuoteAsync(string boardName, CancellationToken ct) => Task.FromResult<QuoteSnap?>(null);
        public Task<OptionQuoteSnap?> GetOptionQuoteAsync(string underlying, DateTime expiry, decimal strike, string side, CancellationToken ct) =>
            Task.FromResult<OptionQuoteSnap?>(null);
        public Task<IReadOnlyList<OptionMarketQuote>> GetOptionQuotesAsync(IReadOnlyList<OptionQuoteRequest> contracts, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<OptionMarketQuote>>([]);
        public Task<FundSummary?> GetFundSummaryAsync(CancellationToken ct) => Task.FromResult<FundSummary?>(null);
        public Task<IReadOnlyList<DayCandle>> GetDayCandlesAsync(string exchange, int instrumentToken, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DayCandle>>([]);
        public Task<IReadOnlyList<DayCandle>> GetIntradayCandlesAsync(string exchange, int instrumentToken, string interval, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DayCandle>>([]);
        public Task<IReadOnlyList<DayCandle>> GetCandlesAsync(string exchange, int instrumentToken, string interval, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DayCandle>>([]);
        public Task<IReadOnlyList<DayCandle>> GetCandlesAsync(string exchange, int instrumentToken, string interval, DateTimeOffset? fromIst, DateTimeOffset? toIst, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<DayCandle>>([]);
    }

    private sealed class StubOrders : IBrokerOrderClient
    {
        public Task<BrokerApiResult<string>> PlaceOrderAsync(BrokerOrderRequest order, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, "1", "ok"));
        public Task<BrokerApiResult<string>> ModifyOrderAsync(string orderId, BrokerOrderRequest order, int remainingQuantity, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, orderId, "ok"));
        public Task<BrokerApiResult<string>> CancelOrderAsync(string orderId, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, orderId, "ok"));
        public Task<BrokerApiResult<IReadOnlyList<BrokerOrder>>> GetOrdersAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerOrder>>(true, [], "ok"));
        public Task<BrokerApiResult<IReadOnlyList<BrokerTrade>>> GetTradesAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerTrade>>(true, [], "ok"));
        public Task<BrokerApiResult<IReadOnlyList<BrokerPosition>>> GetPositionsAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerPosition>>(true, [], "ok"));
        public Task<BrokerApiResult<BrokerMargin>> CalculateMarginAsync(BrokerOrderRequest order, CancellationToken ct) =>
            Task.FromResult(BrokerApiResult<BrokerMargin>.Fail("n/a"));
        public Task<BrokerApiResult<bool>> ConvertPositionAsync(string tradingSymbol, string exchange, string transactionType, int quantity, string oldProduct, string newProduct, CancellationToken ct) =>
            Task.FromResult(BrokerApiResult<bool>.Fail("n/a"));
    }
}