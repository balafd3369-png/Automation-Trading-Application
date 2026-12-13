using System.Text.Json;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Tests.Broker;

public sealed class DhanReferenceFeedTests
{
    [Theory]
    [InlineData("NIFTY", 13)]
    [InlineData("BANKNIFTY", 25)]
    [InlineData("FINNIFTY", 27)]
    [InlineData("SENSEX", 51)]
    public void Index_map_matches_dhan_docs(string name, int securityId)
    {
        Assert.True(DhanIndexMap.TryGetSecurityId(name, out var id));
        Assert.Equal(securityId, id);
        Assert.True(DhanIndexMap.TryGetBoardName(securityId, out var board));
        Assert.Equal(name, board, ignoreCase: true);
    }

    [Fact]
    public void Parse_candle_arrays_reads_parallel_ohlc_timestamps()
    {
        const string json = """
            {
              "open": [100, 101],
              "high": [102, 103],
              "low": [99, 100],
              "close": [101, 102],
              "timestamp": [1700000000, 1700000300]
            }
            """;
        using var doc = JsonDocument.Parse(json);
        var candles = DhanReferenceFeed.ParseCandleArrays(doc.RootElement);
        Assert.Equal(2, candles.Count);
        Assert.Equal(101m, candles[0].Close);
        Assert.Equal(102m, candles[1].Close);
    }

    [Fact]
    public void Parse_candle_arrays_reads_success_wrapper_and_ms_epoch()
    {
        const string json = """
            {
              "status": "success",
              "data": {
                "open": [100],
                "high": [101],
                "low": [99],
                "close": [100.5],
                "timestamp": [1700000000000]
              }
            }
            """;
        using var doc = JsonDocument.Parse(json);
        var candles = DhanReferenceFeed.ParseCandleArrays(doc.RootElement);
        Assert.Single(candles);
        Assert.Equal(100.5m, candles[0].Close);
    }
}