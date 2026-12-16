using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class SharedPaperLedgerManualMergeTests : IDisposable
{
    private readonly string _dbPath = Path.Combine(Path.GetTempPath(), $"twb-ledger-{Guid.NewGuid():N}.sqlite");

    [Fact]
    public void QueryManualPaperTrades_reads_active_user_not_strategy_engine_ledger()
    {
        var identity = new SystemIdentityOptions
        {
            StrategyEngineUserId = "strategy-engine",
            SharedStrategyPaperPnl = true,
        };
        var current = new CurrentUserAccessor();
        current.SetUser("admin-user", UserRoles.Admin);
        var store = new TradeHistoryStore(Config(), new DatabaseOptions(), current, identity, NullLogger<TradeHistoryStore>.Instance);

        SeedManualTrade(store, "admin-user", "NIFTY");
        SeedManualTrade(store, "strategy-engine", "RELIANCE");

        var manual = store.QueryManualPaperTrades(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1), 10_000m);

        Assert.Contains(manual, t => t.Underlying == "NIFTY");
        Assert.DoesNotContain(manual, t => t.Underlying == "RELIANCE");
    }

    [Fact]
    public void Paper_trades_query_includes_viewer_manual_rows_when_shared_strategy_ledger()
    {
        var identity = new SystemIdentityOptions
        {
            StrategyEngineUserId = "strategy-engine",
            SharedStrategyPaperPnl = true,
            AllowAnonymousLocalUser = false,
        };
        var current = new CurrentUserAccessor();
        current.SetUser("admin-user", UserRoles.Admin);
        var store = new TradeHistoryStore(Config(), new DatabaseOptions(), current, identity, NullLogger<TradeHistoryStore>.Instance);

        SeedManualTrade(store, "admin-user", "NIFTY");
        SeedManualTrade(store, "strategy-engine", "RELIANCE");

        var response = store.QueryPaperTrades("today", DateTimeOffset.UtcNow, 100_000m);

        Assert.Contains(response.Trades, t => t.Underlying == "NIFTY");
        Assert.Contains(response.Trades, t => t.Underlying == "RELIANCE");
    }

    private static void SeedManualTrade(TradeHistoryStore store, string userId, string symbol)
    {
        using (store.RunAsUser(userId))
        {
            var proposal = new PaperTradeProposal(
                $"{userId}-{symbol}-t",
                "STOCK",
                symbol,
                "LONG",
                1,
                100m,
                0,
                0,
                "test",
                DateTimeOffset.UtcNow.AddHours(1),
                TradeHistoryStore.ManualStrategyId,
                symbol,
                CapitalRequired: 100m,
                Legs: [new PaperTradeLegProposal($"{userId}-leg", symbol, symbol, "STOCK", "BUY", 1, 1, 100m)]);
            var legs = new List<PaperPositionLegSnapshot>
            {
                new($"{userId}-leg", symbol, "BUY", 1, 100m, 100m, 0m),
            };
            store.SaveManualPaperTradeOpen(proposal, legs, DateTimeOffset.UtcNow);
        }
    }

    private IConfiguration Config() =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["TradeHistory:DatabasePath"] = _dbPath })
            .Build();

    public void Dispose()
    {
        if (File.Exists(_dbPath))
        {
            File.Delete(_dbPath);
        }
    }
}