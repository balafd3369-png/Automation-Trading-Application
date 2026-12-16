using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Tests.Services;

public sealed class ManualOrderCapitalValidatorTests
{
    [Fact]
    public void Admin_paper_orders_skip_capital_limit()
    {
        var current = new CurrentUserAccessor();
        current.SetUser("admin-1", UserRoles.Admin);
        var validator = new ManualOrderCapitalValidator(
            history: null!,
            paper: null!,
            users: null!,
            current);

        var result = validator.ValidatePaper(requiredCapital: 500_000_000m);

        Assert.True(result.Allowed);
        Assert.Equal(PaperCapitalPolicy.AdminNotionalCap, result.AvailableCapital);
    }
}