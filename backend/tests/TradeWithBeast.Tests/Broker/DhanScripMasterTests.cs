using TradeWithBeast.Broker;

namespace TradeWithBeast.Tests.Broker;

public sealed class DhanScripMasterTests
{
    [Fact]
    public void Parse_compact_csv_maps_nse_equity_symbols()
    {
        const string csv = """
            SEM_EXM_EXCH_ID,SEM_TRADING_SYMBOL,SEM_SMST_SECURITY_ID,SEM_INSTRUMENT_NAME
            NSE,RELIANCE,2885,EQUITY
            BSE,FOO,1,EQUITY
            NSE,NIFTY,13,INDEX
            """;

        var map = DhanScripMaster.ParseCompactCsv(csv);
        Assert.True(map.TryGetValue("RELIANCE", out var id));
        Assert.Equal(2885, id);
        Assert.False(map.ContainsKey("FOO"));
        Assert.False(map.ContainsKey("NIFTY"));
    }
}