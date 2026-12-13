namespace TradeWithBeast.Services;

/// <summary>Guards against index spot leaking into option premium/chart anchors.</summary>
public static class OptionPremiumValidator
{
    public static bool LooksLikeOptionPremium(decimal premium, decimal underlyingLast)
    {
        if (premium <= 0)
        {
            return false;
        }

        if (underlyingLast <= 0)
        {
            return premium < 50_000m;
        }

        if (premium > underlyingLast * 0.22m)
        {
            return false;
        }

        var deviation = Math.Abs(premium - underlyingLast) / underlyingLast;
        return deviation > 0.02m;
    }
}