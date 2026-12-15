using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.MarketData;

public class StreamDriftGuardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 4, 25, 0, TimeSpan.Zero);

    [Fact]
    public void Small_differences_keep_stream_in_charge()
    {
        var guard = new StreamDriftGuard();
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25845m, 25850m, T0));
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25845m, 25850m, T0.AddSeconds(30)));
    }

    [Fact]
    public void Brief_divergence_is_tolerated()
    {
        var guard = new StreamDriftGuard();
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25922m, 25822m, T0));
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25922m, 25822m, T0.AddSeconds(10)));
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25830m, 25822m, T0.AddSeconds(12)));
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25922m, 25822m, T0.AddSeconds(20)));
    }

    [Fact]
    public void Sustained_divergence_hands_price_to_rest_and_drops_stale_ticks()
    {
        var guard = new StreamDriftGuard();
        Assert.False(guard.ObserveRestWhileStreamOwns("NIFTY", 25922m, 25822m, T0));
        Assert.True(guard.ObserveRestWhileStreamOwns("NIFTY", 25922m, 25822m, T0.AddSeconds(16)));

        Assert.True(guard.IsDistrusted("NIFTY", T0.AddSeconds(30)));
        Assert.True(guard.ShouldDropStreamTick("NIFTY", 25925m, 25822m, T0.AddSeconds(30)));
        Assert.False(guard.ShouldDropStreamTick("NIFTY", 25824m, 25822m, T0.AddSeconds(30)));
        Assert.False(guard.IsDistrusted("BANKNIFTY", T0.AddSeconds(30)));

        Assert.False(guard.IsDistrusted("NIFTY", T0.AddSeconds(16) + StreamDriftGuard.DistrustFor));
    }
}
