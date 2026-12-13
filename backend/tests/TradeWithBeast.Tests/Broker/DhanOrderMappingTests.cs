using TradeWithBeast.Broker;

namespace TradeWithBeast.Tests.Broker;

public sealed class DhanOrderMappingTests
{
    [Theory]
    [InlineData("MIS", "INTRADAY")]
    [InlineData("CNC", "CNC")]
    [InlineData("NRML", "MARGIN")]
    public void Product_mapping(string product, string expected) =>
        Assert.Equal(expected, DhanOrderMapping.MapProductType(product));

    [Theory]
    [InlineData("NSE", false, "NSE_EQ")]
    [InlineData("NFO", true, "NSE_FNO")]
    [InlineData("BFO", true, "BSE_FNO")]
    public void Segment_mapping(string exchange, bool deriv, string expected) =>
        Assert.Equal(expected, DhanOrderMapping.MapExchangeSegment(exchange, deriv));

    [Fact]
    public void Derivative_symbol_detection() =>
        Assert.True(DhanOrderMapping.LooksLikeDerivativeSymbol("NIFTY25NOV25600CE"));
}