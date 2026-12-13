using TradeWithBeast.Broker;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

/// <summary>Phase 1A — MIDCPNIFTY platform index expansion (feed + pipeline registration).</summary>
public sealed class MidcpNiftyPlatformExpansionTests
{
    [Fact]
    public void PlatformSymbols_includes_MIDCPNIFTY()
    {
        Assert.Contains(PlatformCandlePipeline.PlatformSymbols, s => s == "MIDCPNIFTY");
        Assert.Equal(5, PlatformCandlePipeline.PlatformSymbols.Length);
    }

    [Theory]
    [InlineData("MIDCPNIFTY", 26074)]
    public void DefaultInstrumentToken_maps_midcpnifty(string name, int expectedToken)
    {
        Assert.Equal(expectedToken, IndexUniverse.DefaultInstrumentToken(name));
    }

    [Fact]
    public void TryResolveBoardByInstrumentToken_maps_26074_to_MIDCPNIFTY()
    {
        Assert.True(IndexUniverse.TryResolveBoardByInstrumentToken(26074, "NSE", out var boardName));
        Assert.Equal("MIDCPNIFTY", boardName, ignoreCase: true);
    }

    [Fact]
    public void PlatformChartSeedDefaults_includes_MIDCPNIFTY_rows()
    {
        var rows = PlatformChartSeedDefaults.BuildAll();
        Assert.Contains(rows, r => r.Symbol == "MIDCPNIFTY" && r.Interval == "5minute");
        Assert.Equal(4, rows.Select(r => r.Symbol).Distinct().Count());
    }
}