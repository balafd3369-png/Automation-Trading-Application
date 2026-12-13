using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class ChartDhanParityTests
{
    [Fact]
    public void PatchFormingBarFromLtp_keeps_open_and_updates_close_only()
    {
        var barIst = new DateTimeOffset(2026, 10, 9, 10, 0, 0, TimeSpan.FromHours(5.5));
        var tail = new ChartBar(barIst.ToUnixTimeSeconds(), 25_480m, 25_510m, 25_470m, 25_505m);
        var patched = ChartDhanParity.PatchFormingBarFromLtp(tail, 25_520m, barIst.AddMinutes(2));
        Assert.Equal(25_480m, patched.Open);
        Assert.Equal(25_520m, patched.Close);
        Assert.True(patched.High >= 25_520m);
    }

    [Fact]
    public void PatchFormingBarFromLtp_ignores_ltp_after_session_close()
    {
        var barIst = new DateTimeOffset(2026, 10, 9, 15, 25, 0, TimeSpan.FromHours(5.5));
        var tail = new ChartBar(barIst.ToUnixTimeSeconds(), 25_480m, 25_510m, 25_470m, 25_505m);
        var patched = ChartDhanParity.PatchFormingBarFromLtp(tail, 25_520m, barIst.AddMinutes(30));
        Assert.Equal(tail, patched);
    }

    [Fact]
    public void AssertHistoricalBarsUnchanged_detects_closed_bar_mutation()
    {
        var bars = new List<ChartBar>
        {
            new(1, 100m, 101m, 99m, 100.5m),
            new(2, 100.5m, 102m, 100m, 101m),
        };
        var bad = new List<ChartBar> { bars[0] with { Close = 99m }, bars[1] };
        Assert.False(ChartDhanParity.AssertHistoricalBarsUnchanged(bars, bad));
    }

    [Fact]
    public void PrepareDhanBars_does_not_round_prices()
    {
        var bars = new List<ChartBar> { new(1, 25_480.15m, 25_510.65m, 25_470.05m, 25_505.95m) };
        var clean = ChartDhanParity.PrepareDhanBars(bars, 0, "5minute", patchFormingBar: false);
        Assert.Equal(25_505.95m, clean[0].Close);
    }

    [Fact]
    public void AssertAllBarsOriginatedFromDhan_rejects_resampled_provenance()
    {
        var bad = new ChartDhanParity.DhanBarProvenance(
            LoadedFromNativeDhanInterval: true,
            Resampled: true,
            TickBuilt: false,
            MStockOrBrokerMerge: false,
            SyntheticPath: false,
            MixedCacheMerge: false);
        Assert.False(ChartDhanParity.AssertAllBarsOriginatedFromDhan(bad, barCount: 10));
    }

    [Fact]
    public void EnforceDhanChartSource_downgrades_when_provenance_invalid()
    {
        var bad = ChartDhanParity.DhanBarProvenance.TrustedNativeDhanLoad with { TickBuilt = true };
        Assert.Equal(
            ChartSource.Synthetic,
            ChartDhanParity.EnforceDhanChartSource(ChartSource.Dhan, bad, barCount: 12));
    }
}