using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;
using TradeWithBeast.Services;
using TradeWithBeast.Tests.Broker;

namespace TradeWithBeast.Tests.Services;

public sealed class LiveExecutionRiskValidatorTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"live-risk-{Guid.NewGuid():N}.db");

    [Fact]
    public void Daily_loss_at_limit_rejects_live_risk()
    {
        var (validator, _, _) = CreateValidator(0);
        var proposal = SampleProposal();
        var snap = Snapshot(realizedPnl: -500m, maxDailyLoss: 500m);
        var result = validator.Validate(proposal, snap, treatMarketAsOpen: true, "corr-daily-loss");
        Assert.False(result.Allowed);
        Assert.Equal("Rejected", result.Decision.RiskDecision);
        Assert.Contains("FAIL", result.Decision.DailyLoss);
    }

    [Fact]
    public void Capital_budget_exhausted_rejects_live_risk()
    {
        var (validator, _, _) = CreateValidator(0);
        var proposal = SampleProposal() with { Quantity = 6500, MaxRisk = 5_000_000m, CapitalRequired = 5_000_000m };
        var snap = Snapshot(allocated: 500m, maxDailyLoss: 50_000m);
        var result = validator.Validate(proposal, snap, treatMarketAsOpen: true, "corr-capital");
        Assert.False(result.Allowed);
        Assert.Contains("insufficient", result.Decision.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Max_open_positions_rejects_live_risk()
    {
        var (validator, _, _) = CreateValidator(0);
        var proposal = SampleProposal();
        var positions = Enumerable.Range(0, 3)
            .Select(i => new PaperPositionSnapshot(
                $"p{i}", "OPTION", "NIFTY", "BULLISH", "test", 65, 100, 101, 90, 120, 0,
                DateTimeOffset.UtcNow, "VERTICAL_DEBIT_SPREAD", "NIFTY", 1_000m, 10_000m))
            .ToList();
        var snap = Snapshot(maxOpen: 3, positions: positions);
        var result = validator.Validate(proposal, snap, treatMarketAsOpen: true, "corr-positions");
        Assert.False(result.Allowed);
        Assert.Contains("3/3", result.Decision.PositionCount);
    }

    [Fact]
    public void Max_orders_per_day_rejects_before_submit()
    {
        var (validator, history, _) = CreateValidator(maxOrdersPerDay: 1);
        history.SaveLiveTrade(SampleProposal() with { Id = "seed-1" }, "MIS");
        var proposal = SampleProposal() with { Id = "seed-2" };
        var snap = Snapshot();
        var result = validator.Validate(proposal, snap, treatMarketAsOpen: true, "corr-max-orders");
        Assert.False(result.Allowed);
        Assert.True(result.DailyOrderLimitExceeded);
    }

    [Fact]
    public async Task Emergency_halt_blocks_confirm_path()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TradeHistory:DatabasePath"] = _path })
            .Build();
        var (_, history, journey) = CreateValidator(0, configuration);
        var emergency = new LiveTradingEmergencyGate();
        emergency.Halt("Emergency stop test.");
        var proposal = SampleProposal();
        var coordinator = BuildCoordinator(
            history, journey, emergency, new TradingLimitsOptions { MaxOrdersPerDay = 0 }, proposal: proposal);
        coordinator.Arm(LiveExecutionCoordinator.ArmAcknowledgement);
        var result = await coordinator.ConfirmAsync(proposal.Id, "MIS", CancellationToken.None);
        Assert.Contains("Emergency stop test", result.ReconciliationStatus);
        var journeyStore = new OrderJourneyStore(
            configuration,
            new DatabaseOptions(),
            new CurrentUserAccessor(),
            new SystemIdentityOptions { AllowAnonymousLocalUser = true },
            NullLogger<OrderJourneyStore>.Instance);
        var rejections = journeyStore.ListRecentRejections(5);
        Assert.Contains(rejections, row =>
            row.LastReason?.Contains("Emergency stop test") == true
            && row.CurrentStage == OrderJourneyStages.RiskRejected);
    }

    [Fact]
    public async Task Successful_live_risk_allows_broker_submit()
    {
        var (validator, history, journey) = CreateValidator(0);
        var emergency = new LiveTradingEmergencyGate();
        var broker = new RecordingBroker();
        var proposal = SampleProposal(
            "ok-1",
            [
                Leg("buy", "NIFTY26SEP25000CE", "BUY", 100m),
                Leg("sell", "NIFTY26SEP25100CE", "SELL", 60m),
            ]);
        var coordinator = BuildCoordinator(
            history, journey, emergency, new TradingLimitsOptions { MaxOrdersPerDay = 0 }, broker, proposal);
        coordinator.Arm(LiveExecutionCoordinator.ArmAcknowledgement);
        await coordinator.ConfirmAsync(proposal.Id, "MIS", CancellationToken.None);
        Assert.NotEmpty(broker.Placed);
    }

    private (LiveExecutionRiskValidator Validator, TradeHistoryStore History, OrderJourneyRecorder Journey) CreateValidator(
        int maxOrdersPerDay,
        IConfiguration? configuration = null)
    {
        configuration ??= new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TradeHistory:DatabasePath"] = _path })
            .Build();
        var user = new CurrentUserAccessor();
        var identity = new SystemIdentityOptions { AllowAnonymousLocalUser = true };
        var db = new DatabaseOptions();
        var history = new TradeHistoryStore(configuration, db, user, identity, NullLogger<TradeHistoryStore>.Instance);
        var ops = new OperationsStore(configuration, db, user, identity, NullLogger<OperationsStore>.Instance);
        var journeyStore = new OrderJourneyStore(configuration, db, user, identity, NullLogger<OrderJourneyStore>.Instance);
        var journey = new OrderJourneyRecorder(journeyStore, ops);
        var validator = new LiveExecutionRiskValidator(
            new PortfolioRiskManager(),
            history,
            new TradingLimitsOptions { MaxOrdersPerDay = maxOrdersPerDay });
        return (validator, history, journey);
    }

    private LiveExecutionCoordinator BuildCoordinator(
        TradeHistoryStore history,
        OrderJourneyRecorder journey,
        LiveTradingEmergencyGate emergency,
        TradingLimitsOptions limits,
        IBrokerOrderClient? broker = null,
        PaperTradeProposal? proposal = null)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TradeHistory:DatabasePath"] = _path })
            .Build();
        var auth = MStockAuthHelper.Create();
        broker ??= new RecordingBroker();
        var orderServices = new ServiceCollection();
        orderServices.AddSingleton(broker);
        var sp = orderServices.BuildServiceProvider();
        var brokers = BrokerConnectionTestKit.Connect(auth, sp.GetRequiredService<IBrokerOrderClient>());
        brokers.OnMStockSessionEstablished();
        var breaker = new BrokerCircuitBreaker(
            brokers,
            new OperationsStore(
                configuration,
                new DatabaseOptions(),
                new CurrentUserAccessor(),
                new SystemIdentityOptions { AllowAnonymousLocalUser = true },
                NullLogger<OperationsStore>.Instance),
            NullLogger<BrokerCircuitBreaker>.Instance);
        proposal ??= SampleProposal();
        return new(
            brokers,
            new StaticProposalSource(proposal),
            history,
            new LiveExecutionOptions { Enabled = true, OrderTimeoutSeconds = 3, TreatMarketAsOpen = true },
            new TradingPlatformOptions { FuturesEnabled = false },
            journey,
            breaker,
            emergency,
            new LiveExecutionRiskValidator(new PortfolioRiskManager(), history, limits),
            NullLogger<LiveExecutionCoordinator>.Instance);
    }

    private static PaperAgentSnapshot Snapshot(
        decimal realizedPnl = 0,
        decimal maxDailyLoss = 5_000m,
        decimal allocated = 100_000m,
        int maxOpen = 30,
        IReadOnlyList<PaperPositionSnapshot>? positions = null) =>
        new(
            true, true, "RUNNING", 100_000m, 0,
            new(allocated, 100_000m, maxDailyLoss, maxOpen), realizedPnl, 0, 0,
            null, positions ?? [], [], DateTimeOffset.UtcNow);

    private static PaperTradeProposal SampleProposal(
        string id = "sample-1",
        IReadOnlyList<PaperTradeLegProposal>? legs = null) =>
        new(
            id, "MULTI_LEG", "NIFTY", "BEARISH", 65,
            40m, 150m, 50m, "evidence", DateTimeOffset.UtcNow.AddMinutes(2),
            "VERTICAL_DEBIT_SPREAD", "NIFTY", 80m, 3_250m, 3_250m, 6_500m, 1m, ["test"],
            legs ?? [Leg("buy", "NIFTY26SEP25000CE", "BUY", 100m), Leg("sell", "NIFTY26SEP25100CE", "SELL", 60m)],
            DateTimeOffset.UtcNow);

    private static PaperTradeLegProposal Leg(string id, string symbol, string side, decimal price) =>
        new(
            id, symbol, "NIFTY", "OPTION", side, 1, 65, price, 25_000m, "CE",
            DateTimeOffset.UtcNow.AddDays(2),
            new("test", "NFO", 123, DateTimeOffset.UtcNow, 0, true, price - 1, price + 1, 1000, 1000, []));

    public void Dispose()
    {
        if (File.Exists(_path)) File.Delete(_path);
    }

    private sealed class StaticProposalSource(PaperTradeProposal proposal) : IPaperProposalSource
    {
        public PaperAgentSnapshot Snapshot() => new(
            true, true, "AWAITING CONFIRMATION", 100_000m, 0,
            new(10_000_000m, 100_000m, 500_000m, 30), 0, 0, 0, proposal, [], [],
            DateTimeOffset.UtcNow);

        public void CompleteExternalProposal(string proposalId, string reason) { }
        public void ReleasePendingProposal(string proposalId, string reason) { }
        public void SetAutoAdmitTrades(bool enabled) { }
    }

    private sealed class RecordingBroker : IBrokerOrderClient
    {
        public List<BrokerOrderRequest> Placed { get; } = [];
        private readonly List<(string Id, BrokerOrderRequest Request)> _brokerOrders = [];
        private int _orderSequence;

        public Task<BrokerApiResult<string>> PlaceOrderAsync(BrokerOrderRequest order, CancellationToken ct)
        {
            Placed.Add(order);
            var id = $"order-{Interlocked.Increment(ref _orderSequence)}";
            _brokerOrders.Add((id, order));
            return Task.FromResult(new BrokerApiResult<string>(true, id, "ok"));
        }

        public Task<BrokerApiResult<BrokerMargin>> CalculateMarginAsync(BrokerOrderRequest order, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<BrokerMargin>(true, new(10_000m, null, null), "ok"));

        public Task<BrokerApiResult<string>> ModifyOrderAsync(string orderId, BrokerOrderRequest order, int remainingQuantity, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, orderId, "ok"));

        public Task<BrokerApiResult<string>> CancelOrderAsync(string orderId, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<string>(true, orderId, "ok"));

        public Task<BrokerApiResult<IReadOnlyList<BrokerOrder>>> GetOrdersAsync(CancellationToken ct)
        {
            var orders = _brokerOrders.Select(pair =>
                new BrokerOrder(
                    pair.Id,
                    "",
                    pair.Request.Exchange,
                    pair.Request.TradingSymbol,
                    pair.Request.TransactionType,
                    pair.Request.Product,
                    pair.Request.OrderType,
                    "COMPLETE",
                    "",
                    "",
                    pair.Request.Quantity,
                    pair.Request.Quantity,
                    0,
                    0,
                    pair.Request.Price,
                    0,
                    pair.Request.Price,
                    "",
                    DateTimeOffset.UtcNow)).ToList();
            return Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerOrder>>(true, orders, "ok"));
        }

        public Task<BrokerApiResult<IReadOnlyList<BrokerTrade>>> GetTradesAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerTrade>>(true, [], "ok"));

        public Task<BrokerApiResult<IReadOnlyList<BrokerPosition>>> GetPositionsAsync(CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<IReadOnlyList<BrokerPosition>>(true, [], "ok"));

        public Task<BrokerApiResult<bool>> ConvertPositionAsync(
            string tradingSymbol, string exchange, string transactionType, int quantity,
            string oldProduct, string newProduct, CancellationToken ct) =>
            Task.FromResult(new BrokerApiResult<bool>(true, true, "ok"));
    }
}

internal static class MStockAuthHelper
{
    public static MStockAuthClient Create()
    {
        var path = Path.Combine(Path.GetTempPath(), $"live-auth-{Guid.NewGuid():N}.json");
        var sessions = new MStockSessionStore(path);
        sessions.SaveToken("test-token");
        return new(
            new StubHttpFactory(new HttpClient()),
            new MStockOptions { ApiKey = "key", RestBaseUrl = "https://api.mstock.trade" },
            sessions,
            new MStockLoginContext(),
            NullLogger<MStockAuthClient>.Instance);
    }

    private sealed class StubHttpFactory(HttpClient client) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => client;
    }
}
