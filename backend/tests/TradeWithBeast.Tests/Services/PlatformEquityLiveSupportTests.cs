using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class PlatformEquityLiveSupportTests
{
    [Fact]
    public void IsLivePlatformSymbol_index_always_true_when_equity_live_disabled()
    {
        var options = new ChartOptions { PlatformEquityLiveEnabled = false };
        Assert.True(PlatformEquityLiveSupport.IsLivePlatformSymbol("NIFTY", options));
        Assert.False(PlatformEquityLiveSupport.IsLivePlatformSymbol("RELIANCE", options));
    }

    [Fact]
    public void IsLivePlatformSymbol_stage1_pilot_canaries_at_max_3()
    {
        var options = new ChartOptions { PlatformEquityLiveEnabled = true, PlatformEquityLiveMaxSymbols = 3 };
        var live = PlatformEquityLiveSupport.GetLiveEquitySymbols(options);
        Assert.Equal(["RELIANCE", "TCS", "INFY"], live);

        foreach (var symbol in live)
        {
            Assert.True(PlatformEquityLiveSupport.IsLivePlatformSymbol(symbol, options));
        }

        Assert.False(PlatformEquityLiveSupport.IsLivePlatformSymbol("ADANIENT", options));
        Assert.False(PlatformEquityLiveSupport.IsLivePlatformSymbol("ZZZZNOTABOARD", options));
    }

    [Fact]
    public void BuildWorkerInstrumentTokens_includes_index_and_registered_pilot_tokens()
    {
        IndexUniverse.RegisterKnownEquityInstrumentTokens();
        var options = new ChartOptions { PlatformEquityLiveEnabled = true, PlatformEquityLiveMaxSymbols = 65 };
        var tokens = PlatformEquityLiveSupport.BuildWorkerInstrumentTokens(options);
        Assert.Contains(26000, tokens);
        Assert.Contains(2885, tokens); // RELIANCE (pilot table)
        Assert.Contains(11536, tokens); // TCS
    }

    [Fact]
    public void BatchSubscribeTokens_splits_large_lists()
    {
        var tokens = Enumerable.Range(1, 95).ToList();
        var batches = PlatformEquityLiveSupport.BatchSubscribeTokens(tokens, batchSize: 50);
        Assert.Equal(2, batches.Count);
        Assert.Equal(50, batches[0].Count);
        Assert.Equal(45, batches[1].Count);
    }
}