using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class PlatformCandleTimestampTests
{
  private static readonly TimeZoneInfo Ist = IndiaStandardTime.Zone;

  [Fact]
  public void ToPostgresTimestamptz_ist_bucket_preserves_instant_and_zero_offset()
  {
    var istLocal = new DateTime(2026, 11, 22, 10, 15, 0, DateTimeKind.Unspecified);
    var istBar = new DateTimeOffset(istLocal, Ist.GetUtcOffset(istLocal));
    Assert.Equal(TimeSpan.FromHours(5.5), istBar.Offset);

    var normalized = PlatformCandleTimestamp.ToPostgresTimestamptz(istBar);

    Assert.Equal(DateTimeKind.Utc, normalized.Kind);
    Assert.Equal(istBar.UtcDateTime, normalized);
    Assert.Equal(istBar.ToUnixTimeSeconds(), new DateTimeOffset(normalized, TimeSpan.Zero).ToUnixTimeSeconds());
  }
}