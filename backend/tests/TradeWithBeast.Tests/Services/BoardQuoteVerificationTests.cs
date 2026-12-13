using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class BoardQuoteVerificationTests
{
    [Fact]
    public void IsDefaultDemoSeed_detects_placeholder_equity_seed()
    {
        var seed = new BoardQuoteVerification.LiveSymbolFields(
            "ICICIPRULI", 100m, 100m, 108m, 92m, 0m, 0, null);
        Assert.True(BoardQuoteVerification.IsDefaultDemoSeed(seed));
    }

    [Fact]
    public void IsCatalogPlaceholderPrice_detects_100_ltp_after_real_zone_history()
    {
        var maruti = new BoardQuoteVerification.LiveSymbolFields(
            "MARUTI", 100m, 100m, 12500m, 12380m, 12450m, 12345, DateTimeOffset.UtcNow);
        Assert.True(BoardQuoteVerification.IsCatalogPlaceholderPrice(maruti));
    }

    [Fact]
    public void IsCatalogPlaceholderPrice_detects_100_ltp_when_previous_close_is_midcap()
    {
        var canbk = new BoardQuoteVerification.LiveSymbolFields(
            "CANBK", 100m, 100m, 136.38m, 132.5m, 132.96m, 10794, DateTimeOffset.UtcNow);
        Assert.True(BoardQuoteVerification.IsCatalogPlaceholderPrice(canbk));
    }

    [Fact]
    public void IsCatalogPlaceholderPrice_detects_100_on_low_priced_equity_when_anchor_below_105()
    {
        var idfc = new BoardQuoteVerification.LiveSymbolFields(
            "IDFCFIRSTB", 100m, 100m, 85.34m, 83.22m, 83.69m, 10794, DateTimeOffset.UtcNow);
        Assert.True(BoardQuoteVerification.IsCatalogPlaceholderPrice(idfc));
    }

    [Fact]
    public void HasVerifiedLiveQuote_requires_token_timestamp_and_non_seed_when_broker_on()
    {
        var seed = new BoardQuoteVerification.LiveSymbolFields(
            "ICICIPRULI", 100m, 100m, 108m, 92m, 0m, 12345, DateTimeOffset.UtcNow);
        Assert.False(BoardQuoteVerification.HasVerifiedLiveQuote(seed, brokerHasSession: true));

        var live = new BoardQuoteVerification.LiveSymbolFields(
            "ICICIPRULI", 612.5m, 608m, 620m, 605m, 610m, 12345, DateTimeOffset.UtcNow);
        if (NseCashSession.IsLiveIntradayWindowNow())
        {
            Assert.True(BoardQuoteVerification.HasVerifiedLiveQuote(live, brokerHasSession: true));
        }
    }

    [Fact]
    public void HasVerifiedLiveQuote_allows_mock_board_without_broker()
    {
        var seed = new BoardQuoteVerification.LiveSymbolFields(
            "ICICIPRULI", 100m, 100m, 108m, 92m, 0m, 0, null);
        Assert.False(BoardQuoteVerification.HasVerifiedLiveQuote(seed, brokerHasSession: false));
    }

    [Fact]
    public void HasVerifiedLiveQuote_off_session_uses_reference_close_not_placeholder_ltp()
    {
        if (NseCashSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        var row = new BoardQuoteVerification.LiveSymbolFields(
            "MARUTI", 12450m, 12400m, 12500m, 12380m, 12450m, 12345, DateTimeOffset.UtcNow);
        Assert.True(BoardQuoteVerification.HasVerifiedLiveQuote(row, brokerHasSession: true));
    }
}
