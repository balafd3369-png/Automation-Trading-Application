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

  [Fact]
  public async Task Historical_sessions_require_all_375_cash_minutes_and_ignore_outside_rows()
  {
    var connection = TimescaleConnection;
    if (string.IsNullOrWhiteSpace(connection))
    {
      return;
    }

    var store = new TimescaleCandleStore(
      Options.Create(new ChartOptions { TimescaleConnection = connection }),
      NullLogger<TimescaleCandleStore>.Instance);
    await store.EnsureSchemaAsync();
    const string symbol = "HISTZONE_TEST";
    const string source = "test-historical-zone";
    var completeDates = new[]
    {
      new DateOnly(2026, 12, 10),
      new DateOnly(2026, 12, 11),
      new DateOnly(2026, 12, 14),
    };
    var rows = new List<PlatformCandleRow>();
    foreach (var date in completeDates)
    {
      for (var minute = 0; minute < 375; minute++)
      {
        var local = date.ToDateTime(new TimeOnly(9, 15)).AddMinutes(minute);
        var time = new DateTimeOffset(local, Ist.GetUtcOffset(local));
        rows.Add(new PlatformCandleRow(
          symbol, "minute", time, 100m, 101m, 99m, 100.5m, 0, source));
      }
    }
    // A denser-looking unsupported interval must not influence the explicit minute policy.
    var mixedLocal = completeDates[^1].ToDateTime(new TimeOnly(10, 0));
    rows.Add(new PlatformCandleRow(
      symbol, "5minute", new DateTimeOffset(mixedLocal, Ist.GetUtcOffset(mixedLocal)),
      100m, 999m, 1m, 100m, 0, source));

    // These must neither alter cash-session OHLC nor make the current session complete.
    var outside = completeDates[^1].ToDateTime(new TimeOnly(9, 14));
    rows.Add(new PlatformCandleRow(
      symbol, "minute", new DateTimeOffset(outside, Ist.GetUtcOffset(outside)),
      100m, 999m, 1m, 100m, 0, source));
    var partialDate = new DateOnly(2026, 12, 15);
    for (var minute = 0; minute < 100; minute++)
    {
      var local = partialDate.ToDateTime(new TimeOnly(9, 15)).AddMinutes(minute);
      rows.Add(new PlatformCandleRow(
        symbol, "minute", new DateTimeOffset(local, Ist.GetUtcOffset(local)),
        200m, 201m, 199m, 200.5m, 0, source));
    }

    try
    {
      await store.UpsertCandlesAsync(rows);
      // Re-upserting the same minute must not inflate the distinct-minute completeness count.
      await store.UpsertCandlesAsync([rows.First(r => r.Interval == "minute" && r.BarTime.Date == rows[^1].BarTime.Date)]);
      var sessions = await store.ReadSessionOhlcAsync(symbol, partialDate, 3);

      Assert.Equal(completeDates, sessions.Select(s => s.TradeDate));
      Assert.All(sessions, s =>
      {
        Assert.Equal(101m, s.High);
        Assert.Equal(99m, s.Low);
      });
      Assert.DoesNotContain(sessions, s => s.TradeDate == partialDate);
    }
    finally
    {
      await store.DeleteCandlesBySourcesAsync(symbol, "minute", [source]);
      await store.DeleteCandlesBySourcesAsync(symbol, "5minute", [source]);
    }
  }

  [Fact]
  public async Task Historical_session_read_propagates_cancellation()
  {
    var store = new TimescaleCandleStore(
      Options.Create(new ChartOptions { TimescaleConnection = TimescaleConnection }),
      NullLogger<TimescaleCandleStore>.Instance);
    using var cts = new CancellationTokenSource();
    cts.Cancel();

    await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
      store.ReadSessionOhlcAsync("NIFTY", new DateOnly(2026, 12, 14), 3, cts.Token));
  }
}