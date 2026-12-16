using TradeWithBeast.Broker;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Broker;

public sealed class OptionSymbolsTests
{
    [Fact]
    public void TryParseBrokerQuoteKey_reads_weekly_nifty_option()
    {
        Assert.True(OptionSymbols.TryParseBrokerQuoteKey("NFO:NIFTY26D2225800CE", out var contract));
        Assert.Equal("NIFTY", contract.Underlying);
        Assert.Equal(25800m, contract.Strike);
        Assert.Equal("CE", contract.Side);
        Assert.Equal(new DateTime(2026, 12, 22), contract.Expiry.Date);
    }

    [Fact]
    public void QuoteKeys_builds_nfo_aliases_for_nifty_option()
    {
        var expiry = new DateTime(2026, 9, 18);
        var keys = OptionSymbols.QuoteKeys("NIFTY", expiry, 23300m, "CE");
        Assert.All(keys, key => Assert.StartsWith("NFO:", key, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, key => key.Contains("23300CE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void QuoteKeys_weekly_expiry_never_falls_back_to_monthly_symbol()
    {
        var keys = OptionSymbols.QuoteKeys("NIFTY", new DateTime(2026, 12, 15), 25900m, "CE");
        Assert.DoesNotContain("NFO:NIFTY26DEC25900CE", keys);
        Assert.Contains("NFO:NIFTY26D1525900CE", keys);
    }

    [Fact]
    public void QuoteKeys_monthly_expiry_includes_monthly_symbol()
    {
        var keys = OptionSymbols.QuoteKeys("BANKNIFTY", new DateTime(2026, 12, 29), 64500m, "PE");
        Assert.Contains("NFO:BANKNIFTY26DEC64500PE", keys);
    }

    [Theory]
    [InlineData("NIFTY", 2026, 12, 12, 2026, 12, 15)]
    [InlineData("SENSEX", 2026, 12, 12, 2026, 12, 17)]
    [InlineData("BANKNIFTY", 2026, 12, 12, 2026, 12, 29)]
    [InlineData("FINNIFTY", 2026, 11, 25, 2026, 12, 29)]
    [InlineData("RELIANCE", 2026, 12, 14, 2026, 12, 29)]
    public void NextOptionExpiryOnOrAfter_follows_exchange_calendar(
        string underlying, int y, int m, int d, int ey, int em, int ed)
    {
        Assert.Equal(new DateTime(ey, em, ed), IndexUniverse.NextOptionExpiryOnOrAfter(underlying, new DateTime(y, m, d)));
    }

    [Fact]
    public void Holiday_shifted_monthly_expiry_is_still_monthly()
    {
        // A last-Tuesday holiday moves expiry to Monday; it still trades under the monthly symbol.
        Assert.True(IndexUniverse.IsMonthlyOptionExpiry("NIFTY", new DateTime(2026, 12, 28)));
        Assert.False(IndexUniverse.IsMonthlyOptionExpiry("NIFTY", new DateTime(2026, 12, 21)));
    }

    [Fact]
    public void QuoteKeys_uses_bfo_for_sensex()
    {
        var expiry = new DateTime(2026, 9, 18);
        var keys = OptionSymbols.QuoteKeys("SENSEX", expiry, 74000m, "PE");
        Assert.All(keys, key => Assert.StartsWith("BFO:", key, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(keys, key => key.Contains("74000PE", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void QuoteKeys_uses_o_for_october_weekly_code()
    {
        var expiry = new DateTime(2026, 10, 6);
        var keys = OptionSymbols.QuoteKeys("BANKNIFTY", expiry, 51300m, "CE");
        Assert.Contains(keys, key => key.Contains("BANKNIFTY26O0651300CE", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(10, "O")]
    [InlineData(11, "N")]
    [InlineData(12, "D")]
    [InlineData(9, "9")]
    public void MonthCode_matches_mstock_weekly_encoding(int month, string expected)
    {
        Assert.Equal(expected, OptionSymbols.MonthCode(month));
    }

    [Fact]
    public void ExpiryIst_sets_market_close_time()
    {
        var expiry = OptionSymbols.ExpiryIst("2026-09-18");
        var ist = IndiaStandardTime.Zone;
        var local = TimeZoneInfo.ConvertTime(expiry, ist);
        Assert.Equal(2026, local.Year);
        Assert.Equal(9, local.Month);
        Assert.Equal(18, local.Day);
        Assert.Equal(15, local.Hour);
        Assert.Equal(30, local.Minute);
    }
}
