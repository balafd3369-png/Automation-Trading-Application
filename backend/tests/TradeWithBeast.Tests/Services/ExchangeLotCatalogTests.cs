using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class ExchangeLotCatalogTests
{
    private const string Csv =
        """
        SEM_EXM_EXCH_ID,SEM_SEGMENT,SEM_SMST_SECURITY_ID,SEM_INSTRUMENT_NAME,SEM_EXPIRY_CODE,SEM_TRADING_SYMBOL,SEM_LOT_UNITS,SEM_CUSTOM_SYMBOL,SEM_EXPIRY_DATE,SEM_STRIKE_PRICE,SEM_OPTION_TYPE,SEM_TICK_SIZE,SEM_EXPIRY_FLAG,SEM_EXCH_INSTRUMENT_TYPE,SEM_SERIES,SM_SYMBOL_NAME
        NSE,D,1,FUTIDX,0,NIFTY-Dec2026-FUT,65.0,NIFTY DEC FUT,2026-12-29 14:30:00,0,,0.1,M,FUTIDX,,NIFTY
        NSE,D,2,OPTIDX,0,NIFTY-Dec2026-26000-CE,65.0,NIFTY 22 DEC 26000 CALL,2026-12-22 14:30:00,26000,CE,0.05,W,OP,,NIFTY
        BSE,D,3,FUTIDX,0,SENSEX-Dec2026-FUT,20.0,SENSEX DEC FUT,2026-12-31 14:30:00,0,,0.1,M,FUTIDX,,SENSEX
        BSE,D,4,FUTIDX,0,SENSEX-Jan2027-FUT,25.0,SENSEX JAN FUT,2027-01-28 14:30:00,0,,0.1,M,FUTIDX,,SENSEX
        NSE,D,5,FUTSTK,0,BAJAJ-AUTO-Dec2026-FUT,75.0,BAJAJ-AUTO DEC FUT,2026-12-29 14:30:00,0,,0.1,M,FUTSTK,,BAJAJ-AUTO
        BSE,D,6,FUTSTK,0,RELIANCE-Dec2026-FUT,999.0,RELIANCE DEC FUT,2026-12-29 14:30:00,0,,0.1,M,FUTSTK,,RELIANCE
        NSE,D,7,FUTSTK,0,RELIANCE-Dec2026-FUT,500.0,RELIANCE DEC FUT,2026-12-29 14:30:00,0,,0.1,M,FUTSTK,,RELIANCE
        NSE,E,8,EQUITY,0,TCS,1.0,TCS,,0,,0.1,,EQ,EQ,TCS
        """;

    private static readonly DateOnly Today = new(2026, 12, 16);

    [Fact]
    public void Reads_index_and_stock_lots()
    {
        var table = ExchangeLotCatalog.Parse(Csv);

        Assert.Equal(65, table.Lookup("NIFTY", null, Today));
        Assert.Equal(75, table.Lookup("BAJAJ-AUTO", null, Today));
        Assert.Null(table.Lookup("TCS", null, Today));
    }

    [Fact]
    public void Lot_follows_the_requested_expiry_series()
    {
        var table = ExchangeLotCatalog.Parse(Csv);

        Assert.Equal(20, table.Lookup("SENSEX", new DateOnly(2026, 12, 31), Today));
        Assert.Equal(25, table.Lookup("SENSEX", new DateOnly(2027, 1, 28), Today));
        Assert.Equal(25, table.Lookup("SENSEX", null, new DateOnly(2027, 1, 2)));
    }

    [Fact]
    public void Nse_lot_wins_over_bse_for_the_same_series()
    {
        var table = ExchangeLotCatalog.Parse(Csv);

        Assert.Equal(500, table.Lookup("RELIANCE", null, Today));
    }
}
