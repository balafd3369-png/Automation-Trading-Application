using TradeWithBeast.Broker;
using TradeWithBeast.Services.MarketData;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class NseEquityInstrumentTokenResolverTests
{
    [Fact]
    public void RegisterEquityInstrumentToken_round_trips_resolve()
    {
        const string symbol = "ZZZPHASE1BTEST";
        const int token = 900_001;
        IndexUniverse.RegisterEquityInstrumentToken(symbol, token);
        Assert.True(IndexUniverse.TryGetEquityInstrumentToken(symbol, out var resolved));
        Assert.Equal(token, resolved);
        Assert.Equal(token, IndexUniverse.DefaultInstrumentToken(symbol));
        Assert.True(IndexUniverse.TryResolveBoardByInstrumentToken(token, "NSE", out var board));
        Assert.Equal(symbol, board);
    }

    [Fact]
    public void Phase1bPilotSymbols_has_ten_entries()
    {
        Assert.Equal(10, IndexUniverse.Phase1bPilotSymbols.Length);
        Assert.Contains("RELIANCE", IndexUniverse.Phase1bPilotSymbols);
        Assert.Contains("HDFCBANK", IndexUniverse.Phase1bPilotSymbols);
    }
}