using TradeWithBeast.Services;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class OptionPremiumValidatorTests
{
    [Fact]
    public void Rejects_index_spot_leaking_as_premium()
    {
        Assert.False(OptionPremiumValidator.LooksLikeOptionPremium(83_654m, 83_600m));
    }

    [Fact]
    public void Accepts_typical_index_option_premium()
    {
        Assert.True(OptionPremiumValidator.LooksLikeOptionPremium(186.5m, 83_600m));
    }
}