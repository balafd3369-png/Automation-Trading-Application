using TradeWithBeast.Broker;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class ChartBarSanitizerTests
{
    [Fact]
    public void Does_not_patch_last_bar_with_live_ltp_when_market_closed()
    {
        var friday = new DateTimeOffset(2026, 10, 23, 15, 10, 0, TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var bars = new List<ChartBar>
        {
            new(friday, 22480m, 22524m, 22476m, 22517m),
        };
        var sanitized = ChartBarSanitizer.SanitizeIntraday(bars, "5minute", 22786m);
        Assert.Equal(22517m, sanitized[^1].Close);
        Assert.True(sanitized[^1].High < 22600m);
    }

    [Fact]
    public void SanitizeIntradayDhanFaithful_keeps_prior_session_ohlc()
    {
        var nov19 = new DateTimeOffset(2026, 11, 19, 15, 10, 0, TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var nov20 = new DateTimeOffset(2026, 11, 20, 15, 10, 0, TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var bars = new List<ChartBar>
        {
            new(nov19, 25488.1m, 25508.15m, 25486.6m, 25503.45m),
            new(nov20, 25750m, 25780m, 25740m, 25760m),
        };
        var sanitized = ChartBarSanitizer.SanitizeIntradayDhanFaithful(bars, "5minute", 25800.6m);
        Assert.Equal(25503.45m, sanitized[0].Close);
        Assert.Equal(25508.15m, sanitized[0].High);
        if (NseCashSession.IsLiveIntradayWindowNow()
            && NseCashSession.BarIstDate(nov20) == NseCashSession.IstToday())
        {
            Assert.Equal(25800.6m, sanitized[^1].Close);
            Assert.True(sanitized[^1].High >= 25800.6m);
        }
        else
        {
            Assert.Equal(25760m, sanitized[^1].Close);
        }
    }

    [Fact]
    public void Clamps_absurd_wick_on_historical_bar()
    {
        var t = new DateTimeOffset(2026, 10, 23, 15, 10, 0, TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var bar = new ChartBar(t, 22480m, 22904m, 22476m, 22517m);
        var clamped = ChartBarSanitizer.ClampWicks(bar, "5minute");
        var bodyHigh = Math.Max(bar.Open, bar.Close);
        Assert.True(clamped.High <= bodyHigh + 160m);
        Assert.True(clamped.High < 22700m);
        Assert.Equal(22517m, clamped.Close);
    }

    [Fact]
    public void FilterChartBarsToLiveAnchor_drops_wrong_scale_history()
    {
        var t1 = 1_700_000_000L;
        var t2 = 1_700_000_900L;
        var junk = new List<ChartBar>
        {
            new(t1, 6900m, 7050m, 6850m, 7000m),
            new(t2, 25500m, 25550m, 25480m, 25540m),
        };
        var kept = ChartBarSanitizer.FilterChartBarsToLiveAnchor(junk, 25_540m, 0.22m);
        Assert.Single(kept);
        Assert.Equal(25_540m, kept[0].Close);
    }

    [Fact]
    public void FixSessionOpenSpikeBars_repairs_stale_session_open_on_first_candle()
    {
        var today = new DateTimeOffset(2026, 10, 24, 9, 15, 0, TimeSpan.FromHours(5.5)).ToUnixTimeSeconds();
        var next = today + 300;
        var bars = new List<ChartBar>
        {
            new(today, 82_400m, 83_650m, 80_000m, 83_620m),
            new(next, 83_610m, 83_670m, 83_600m, 83_654m),
        };
        var fixedBars = ChartBarSanitizer.FixSessionOpenSpikeBars(bars, 83_654m, 82_556m, "5minute");
        Assert.Equal(83_620m, fixedBars[0].Close);
        Assert.True(fixedBars[0].High - fixedBars[0].Low < 250m);
    }

    [Fact]
    public void TryRescaleStaleSessionToLive_rescales_uniform_stale_index_session_to_live_ltp()
    {
        var anchor = 64_635.2m;
        var staleClose = 62_198.04m;
        var ratio = anchor / staleClose;
        var bars = new List<ChartBar>
        {
            new(1_795_168_200L, 62_139.5m, 62_170.71m, 62_126.34m, 62_157.55m),
            new(1_795_168_500L, 62_161.86m, 62_190.59m, 62_150m, 62_180.90m),
            new(1_795_168_500L + 300, 62_180.9m, 62_194.06m, 62_170m, staleClose),
        };
        var scaled = ChartBarSanitizer.TryRescaleStaleSessionToLive(bars, anchor);
        Assert.Equal(3, scaled.Count);
        Assert.True(Math.Abs(scaled[^1].Close - anchor) / anchor < 0.0001m);
        Assert.True(Math.Abs(scaled[0].Close - 62_157.55m * ratio) / anchor < 0.0001m);
    }

    [Fact]
    public void TryRescaleUniformDrift_rescales_broker_chunk_on_wrong_index_scale()
    {
        var anchor = 25_540m;
        var bars = new List<ChartBar>
        {
            new(1_700_000_000L, 6900m, 7050m, 6850m, 7000m),
            new(1_700_000_900L, 6905m, 7020m, 6888m, 6932m),
            new(1_700_001_800L, 6951.5m, 25_526.85m, 6951m, 25_526.85m),
        };
        var scaled = ChartBarSanitizer.TryRescaleUniformDrift(bars, anchor);
        Assert.Equal(3, scaled.Count);
        Assert.True(Math.Abs(scaled[0].Close - 25_800m) / anchor < 0.06m);
        Assert.True(Math.Abs(scaled[1].Close - 25_600m) / anchor < 0.06m);
        Assert.Equal(25_526.85m, scaled[2].Close);
        Assert.True(Math.Abs(scaled[2].Open - scaled[2].Close) / anchor < 0.02m);
    }
}
