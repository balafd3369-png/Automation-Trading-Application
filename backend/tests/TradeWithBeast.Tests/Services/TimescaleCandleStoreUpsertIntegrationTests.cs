using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TradeWithBeast.Configuration;
using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class TimescaleCandleStoreUpsertIntegrationTests
{
  private static readonly TimeZoneInfo Ist = IndiaStandardTime.Zone;

  private static string? TimescaleConnection =>
      Environment.GetEnvironmentVariable("Chart__TimescaleConnection")
      ?? "Host=127.0.0.1;Port=5433;Database=charts;Username=platform;Password=platform";

  [Fact]
  public async Task Upsert_ist_bar_for_platform_indices_succeeds()
  {
    var connection = TimescaleConnection;
    if (string.IsNullOrWhiteSpace(connection))
    {
      return;
    }

    var options = Options.Create(new ChartOptions { TimescaleConnection = connection });
    var store = new TimescaleCandleStore(options, NullLogger<TimescaleCandleStore>.Instance);

    try
    {
      await store.EnsureSchemaAsync();
    }
    catch (Exception ex)
    {
      Assert.Fail($"Timescale not reachable for integration test: {ex.Message}");
    }

    var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist);
    foreach (var symbol in PlatformCandlePipeline.PlatformSymbols)
    {
      var bucket = ChartSessionMerger.BucketStartIst(nowIst, 5);
      var row = new PlatformCandleRow(symbol, "5minute", bucket, 25_000m, 25_001m, 24_999m, 25_000.5m, 0, "test-ist-upsert");
      await store.UpsertCandlesAsync([row]);

      var read = await store.ReadCandlesAsync(symbol, "5minute", 5);
      Assert.Contains(read, r => r.Symbol == symbol && r.BarTime.ToUnixTimeSeconds() == bucket.ToUnixTimeSeconds());
    }
  }
}