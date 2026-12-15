using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging.Abstractions;
using TradeWithBeast.Controllers;
using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Integration;

public class BoardHistoricalZonesControllerTests
{
    [Fact]
    public async Task Rejects_malformed_future_unknown_and_insufficient_requests()
    {
        var controller = CreateController(new FakeStore([]));
        Assert.IsType<BadRequestObjectResult>(await controller.GetHistoricalZones("NIFTY", "14-12-2026", default));
        Assert.IsType<BadRequestObjectResult>(await controller.GetHistoricalZones(
            "NIFTY", NseCashSession.IstToday().AddDays(1).ToString("yyyy-MM-dd"), default));
        Assert.IsType<NotFoundObjectResult>(await controller.GetHistoricalZones(
            "NOT-A-SYMBOL", "2026-12-14", default));
        Assert.IsType<NotFoundObjectResult>(await controller.GetHistoricalZones(
            " ", "2026-12-14", default));
        Assert.IsType<NotFoundObjectResult>(await controller.GetHistoricalZones(
            "NIFTY", "2026-12-14", default));
    }

    [Fact]
    public async Task Rejects_current_session_while_it_is_forming()
    {
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        var controller = CreateController(new FakeStore([]));
        Assert.IsType<BadRequestObjectResult>(await controller.GetHistoricalZones(
            "NIFTY", NseCashSession.IstToday().ToString("yyyy-MM-dd"), default));
    }

    [Fact]
    public async Task Returns_historical_zones_for_complete_sessions()
    {
        var sessions = new[]
        {
            new StoredSessionOhlc(new DateOnly(2026, 12, 10), 25600m, 26015.65m, 25456m, 25800m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 11), 25590.35m, 25953.90m, 25549.90m, 25900m),
            new StoredSessionOhlc(new DateOnly(2026, 12, 14), 25989.15m, 26046.40m, 25798.35m, 25950m),
        };
        var controller = CreateController(new FakeStore(sessions));

        var result = Assert.IsType<OkObjectResult>(
            await controller.GetHistoricalZones("nifty", "2026-12-14", default));

        var zones = Assert.IsType<TradeWithBeast.Models.HistoricalZoneResponse>(result.Value);
        Assert.Equal(25971.53m, zones.B1);
        Assert.Equal(new DateOnly(2026, 12, 11), zones.PreviousTradeDate);
    }

    [Fact]
    public async Task Propagates_request_cancellation()
    {
        var controller = CreateController(new FakeStore([]));
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            controller.GetHistoricalZones("NIFTY", "2026-12-14", cts.Token));
    }

    private static BoardController CreateController(ICandleStore store)
    {
        var env = new TestWebHostEnvironment { ContentRootPath = AppContext.BaseDirectory };
        var catalog = new EquitySymbolCatalog(env, NullLogger<EquitySymbolCatalog>.Instance);
        return new BoardController(
            null!, null!, null!, null!, null!,
            NullLogger<BoardController>.Instance,
            null!, store, catalog);
    }

    private sealed class FakeStore(IReadOnlyList<StoredSessionOhlc> sessions) : ICandleStore
    {
        public Task<IReadOnlyList<StoredSessionOhlc>> ReadSessionOhlcAsync(
            string symbol, DateOnly throughDate, int maxSessions, CancellationToken cancellationToken = default) =>
            cancellationToken.IsCancellationRequested
                ? Task.FromCanceled<IReadOnlyList<StoredSessionOhlc>>(cancellationToken)
                : Task.FromResult(sessions);
        public Task EnsureSchemaAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpsertCandlesAsync(IReadOnlyList<PlatformCandleRow> rows, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task UpsertHistoricalCandlesAsync(IReadOnlyList<PlatformCandleRow> rows, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<int> DeleteCandlesBySourcesAsync(string symbol, string interval, IReadOnlyList<string> sources, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<IReadOnlyList<PlatformCandleRow>> ReadCandlesAsync(string symbol, string interval, int maxBars, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<PlatformCandleRow>>([]);
        public Task<int> CountBarsForIstDateAsync(string symbol, string interval, DateOnly istDate, CancellationToken cancellationToken = default) => Task.FromResult(0);
        public Task<(int TotalBars, int DistinctSessionDays)> CountStoredDepthAsync(string symbol, string interval, CancellationToken cancellationToken = default) => Task.FromResult((0, 0));
        public Task<IReadOnlyDictionary<DateOnly, int>> GetSessionBarCountsAsync(string symbol, string interval, DateOnly fromDateIst, DateOnly toDateIst, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<DateOnly, int>>(new Dictionary<DateOnly, int>());
        public Task<IReadOnlyDictionary<string, StoredSessionSnapshot>> ReadSessionSnapshotsAsync(DateOnly istDate, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyDictionary<string, StoredSessionSnapshot>>(new Dictionary<string, StoredSessionSnapshot>());
    }

    private sealed class TestWebHostEnvironment : IWebHostEnvironment
    {
        public string ApplicationName { get; set; } = "TradeWithBeast.Tests";
        public IFileProvider WebRootFileProvider { get; set; } = new NullFileProvider();
        public string WebRootPath { get; set; } = "";
        public string EnvironmentName { get; set; } = "Testing";
        public string ContentRootPath { get; set; } = "";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
