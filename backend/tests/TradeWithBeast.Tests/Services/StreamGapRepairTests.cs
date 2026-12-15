using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;

namespace TradeWithBeast.Tests.Services;

public sealed class StreamGapRepairTests
{
    private static readonly DateOnly TradingDay = FindTradingDay();

    private static DateOnly FindTradingDay()
    {
        var d = new DateOnly(2026, 12, 14);
        while (!NseCashSession.IsTradingDay(d))
        {
            d = d.AddDays(1);
        }

        return d;
    }

    private static DateTime At(int hour, int minute) => TradingDay.ToDateTime(new TimeOnly(hour, minute));

    [Fact]
    public void Gap_repair_waits_until_fifteen_minute_bucket_has_closed()
    {
        var gap = At(10, 1);
        Assert.False(SessionDataRecoveryService.IsStreamGapRepairDue(gap, At(10, 10), TradingDay, notYetRepaired: true));
        Assert.True(SessionDataRecoveryService.IsStreamGapRepairDue(gap, At(10, 16), TradingDay, notYetRepaired: true));
    }

    [Fact]
    public void Gap_repair_skips_already_repaired_and_out_of_session_gaps()
    {
        Assert.False(SessionDataRecoveryService.IsStreamGapRepairDue(At(10, 1), At(11, 0), TradingDay, notYetRepaired: false));
        Assert.False(SessionDataRecoveryService.IsStreamGapRepairDue(At(8, 30), At(11, 0), TradingDay, notYetRepaired: true));
        Assert.False(SessionDataRecoveryService.IsStreamGapRepairDue(At(15, 45), At(16, 30), TradingDay, notYetRepaired: true));
    }

    [Fact]
    public void Broker_history_may_replace_worker_bar_only_after_bucket_closes()
    {
        var bar = new DateTimeOffset(2026, 12, 14, 4, 30, 0, TimeSpan.Zero);
        Assert.False(TimescaleCandleStore.IsBucketClosed(bar, "5minute", bar.AddMinutes(4)));
        Assert.True(TimescaleCandleStore.IsBucketClosed(bar, "5minute", bar.AddMinutes(5)));
        Assert.False(TimescaleCandleStore.IsBucketClosed(bar, "15minute", bar.AddMinutes(10)));
        Assert.True(TimescaleCandleStore.IsBucketClosed(bar, "minute", bar.AddMinutes(1)));
    }
}
