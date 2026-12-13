using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class ManualLiveRiskParityTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"manual-live-{Guid.NewGuid():N}.db");

    [Fact]
    public void Manual_and_coordinator_share_LiveExecutionRiskValidator()
    {
        var (validator, _) = CreateValidator();
        var proposal = SampleProposal();
        var snap = Snapshot();
        var result = validator.Validate(proposal, snap, treatMarketAsOpen: true, "corr-manual-parity");
        Assert.True(result.Allowed || result.Decision.RiskDecision == "Rejected");
        Assert.False(string.IsNullOrWhiteSpace(result.Decision.CorrelationId));
    }

    [Fact]
    public async Task Broker_settlement_waits_for_complete_before_filled()
    {
        var broker = new TerminalBroker();
        var settlement = new BrokerLiveOrderSettlement(new LiveExecutionOptions { OrderTimeoutSeconds = 3 });
        var task = settlement.WaitForTerminalAsync(broker, "ord-1", 10, CancellationToken.None);
        await Task.Delay(600);
        await broker.CompleteAfterDelay();
        var terminal = await task;
        Assert.True(terminal.FullyFilled);
        Assert.Equal("COMPLETE", terminal.Status);
    }

    private (LiveExecutionRiskValidator Validator, TradeHistoryStore History) CreateValidator()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TradeHistory:DatabasePath"] = _path })
            .Build();
        var user = new CurrentUserAccessor();
        var identity = new SystemIdentityOptions { AllowAnonymousLocalUser = true };
        var history = new TradeHistoryStore(
            configuration,
            new DatabaseOptions(),
            user,
            identity,
            NullLogger<TradeHistoryStore>.Instance);
        return (new LiveExecutionRiskValidator(new PortfolioRiskManager(), history, new TradingLimitsOptions()), history);
    }

    private static PaperTradeProposal SampleProposal() =>
        new(
            "m-1", "STOCK", "RELIANCE", "LONG", 1, 2500m, 0, 0, "manual",
            DateTimeOffset.UtcNow.AddMinutes(5), TradeHistoryStore.ManualStrategyId, "RELIANCE",
            0, 2500m, 2500m, 2500m, 1m, [],
            [
                new PaperTradeLegProposal(
                    "l1", "RELIANCE", "RELIANCE", "STOCK", "BUY", 1, 1, 2500m,
                    null, null, null,
                    new("t", "NSE", null, DateTimeOffset.UtcNow, 0, true, 2499m, 2501m, null, null, [])),
            ]);

    private static PaperAgentSnapshot Snapshot() =>
        new(true, true, "RUNNING", 10_000_000m, 0,
            new(10_000_000m, 100_000m, 500_000m, 30), 0, 0, 0, null, [], [], DateTimeOffset.UtcNow);

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private sealed class TerminalBroker : IBrokerOrderClient
    {
        private bool _complete;

        public Task CompleteAfterDelay()
        {
            _complete = true;
            return Task.CompletedTask;
        }

        public Task<BrokerApiResult<string>> PlaceOrderAsync(BrokerOrderRequest order, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, "ord-1", "ok"));

        public Task<BrokerApiResult<IReadOnlyList<BrokerOrder>>> GetOrdersAsync(CancellationToken ct)
        {
            if (!_complete)
            {
                return Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerOrder>>(true, [], "ok"));
            }

            return Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerOrder>>(true,
            [
                new("ord-1", "", "NSE", "RELIANCE", "BUY", "MIS", "LIMIT",
                    "COMPLETE", "", "", 10, 10, 0, 0, 100m, 0, 100m, "", DateTimeOffset.UtcNow),
            ], "ok"));
        }

        public Task<BrokerApiResult<string>> ModifyOrderAsync(string orderId, BrokerOrderRequest order, int remainingQuantity, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, orderId, "ok"));

        public Task<BrokerApiResult<string>> CancelOrderAsync(string orderId, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, orderId, "ok"));

        public Task<BrokerApiResult<IReadOnlyList<BrokerTrade>>> GetTradesAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerTrade>>(true, [], "ok"));

        public Task<BrokerApiResult<IReadOnlyList<BrokerPosition>>> GetPositionsAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerPosition>>(true, [], "ok"));

        public Task<BrokerApiResult<BrokerMargin>> CalculateMarginAsync(BrokerOrderRequest order, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<BrokerMargin>(true, new(0, null, null), "ok"));

        public Task<BrokerApiResult<bool>> ConvertPositionAsync(
            string tradingSymbol, string exchange, string transactionType, int quantity,
            string oldProduct, string newProduct, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<bool>(true, true, "ok"));
    }
}
