namespace TradeWithBeast.Services;

/// <summary>Platform admins bypass per-user paper capital limits for manual paper orders.</summary>
public static class PaperCapitalPolicy
{
    /// <summary>Displayed as allocated/available for unlimited admin paper trading.</summary>
    public const decimal AdminNotionalCap = 999_999_999_999m;

    public static bool UnlimitedManualPaper(ICurrentUserAccessor user) => user.IsAdmin;
}