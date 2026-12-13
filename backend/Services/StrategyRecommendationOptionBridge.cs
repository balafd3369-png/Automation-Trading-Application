using System.Globalization;
using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>
/// Maps live strategy feed cards to tradeable option contracts using the same path as
/// <see cref="FeedPaperCandidateBuilder"/> (feed → market context → legs).
/// </summary>
public sealed class StrategyRecommendationOptionBridge
{
    private readonly StrategyRecommendationEngine _feed;
    private readonly MarketContextService _marketContext;
    private readonly PaperDecisionEngine _decisions;

    public StrategyRecommendationOptionBridge(
        StrategyRecommendationEngine feed,
        MarketContextService marketContext,
        PaperDecisionEngine decisions)
    {
        _feed = feed;
        _marketContext = marketContext;
        _decisions = decisions;
    }

    public async Task<StrategyRecommendationOptionContractResponse> ResolveAsync(
        string strategyId,
        string underlying,
        CancellationToken ct)
    {
        var normalizedUnderlying = underlying.Trim();
        var feed = _feed.BuildFeed(ct);
        var rec = feed.LiveNow.FirstOrDefault(r =>
            r.StrategyId.Equals(strategyId.Trim(), StringComparison.OrdinalIgnoreCase)
            && r.Symbol.Equals(normalizedUnderlying, StringComparison.OrdinalIgnoreCase));

        if (rec is null)
        {
            return Unavailable(
                strategyId,
                normalizedUnderlying,
                ["No live recommendation for this strategy and underlying."]);
        }

        var context = await _marketContext.BuildAsync(ct);
        var strategyCode = StrategyRecommendationEngine.StrategyCodeFromCatalog(
            StrategyRecommendationEngine.MapStrategyCode(rec.StrategyId));

        var candidate = FeedPaperCandidateBuilder.FromRecommendation(rec, context)
            ?? _decisions.Rank(context, new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase))
                .FirstOrDefault(c =>
                    c.Strategy.Equals(strategyCode, StringComparison.OrdinalIgnoreCase)
                    && c.Underlying.Equals(normalizedUnderlying, StringComparison.OrdinalIgnoreCase));

        if (candidate is null || candidate.Legs.Count == 0)
        {
            return Unavailable(
                rec.StrategyId,
                normalizedUnderlying,
                ["No paper candidate with legs for this setup (quotes or context may be loading)."],
                rec);
        }

        var legDtos = candidate.Legs.Select(MapLegDto).ToList();
        var structureSummary = BuildStructureSummary(rec.StrategyName, candidate.Legs);
        var optionLegs = candidate.Legs
            .Where(l => l.InstrumentType.Equals("OPTION", StringComparison.OrdinalIgnoreCase))
            .ToList();

        if (optionLegs.Count == 0)
        {
            var primary = candidate.Legs[0];
            return new StrategyRecommendationOptionContractResponse(
                Available: true,
                Validated: true,
                ValidationErrors: [],
                rec.StrategyId,
                rec.StrategyName,
                normalizedUnderlying,
                rec.Direction,
                rec.Headline,
                rec.WhyNow,
                primary.InstrumentType,
                primary.Symbol,
                null,
                null,
                null,
                primary.Price > 0 ? primary.Price : null,
                primary.Ratio > 0 ? primary.Ratio : 1,
                MultiLeg: candidate.Legs.Count > 1,
                LegCount: candidate.Legs.Count,
                legDtos,
                structureSummary,
                PrimaryLegIndex: 0);
        }

        var ticketLeg = optionLegs.FirstOrDefault(l =>
            l.Side.Equals("BUY", StringComparison.OrdinalIgnoreCase)) ?? optionLegs[0];
        var primaryIndex = candidate.Legs.ToList().FindIndex(l => ReferenceEquals(l, ticketLeg));
        if (primaryIndex < 0)
        {
            primaryIndex = candidate.Legs.ToList().FindIndex(l =>
                l.Symbol.Equals(ticketLeg.Symbol, StringComparison.OrdinalIgnoreCase)
                && l.Strike == ticketLeg.Strike);
        }

        var errors = ValidateOptionLeg(ticketLeg, context, normalizedUnderlying);
        var expiryYmd = ticketLeg.Expiry is { } exp
            ? exp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
        var validated = errors.Count == 0;

        return new StrategyRecommendationOptionContractResponse(
            Available: true,
            Validated: validated,
            ValidationErrors: errors,
            rec.StrategyId,
            rec.StrategyName,
            normalizedUnderlying,
            rec.Direction,
            rec.Headline,
            rec.WhyNow,
            "OPTION",
            ticketLeg.Symbol,
            expiryYmd,
            ticketLeg.Strike,
            ticketLeg.OptionRight,
            ticketLeg.Price,
            ticketLeg.Ratio > 0 ? ticketLeg.Ratio : 1,
            MultiLeg: candidate.Legs.Count > 1,
            LegCount: candidate.Legs.Count,
            legDtos,
            structureSummary,
            primaryIndex >= 0 ? primaryIndex : 0);
    }

    private static StrategyRecommendationLegDto MapLegDto(StrategyLeg leg)
    {
        var expiryYmd = leg.Expiry is { } exp
            ? exp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : null;
        var qty = leg.Ratio > 0 ? leg.Ratio : 1;
        return new(
            leg.InstrumentType,
            leg.Side,
            leg.Symbol,
            leg.Underlying,
            leg.Strike,
            leg.OptionRight,
            expiryYmd,
            leg.Price,
            qty);
    }

    private static IReadOnlyList<string> BuildStructureSummary(
        string strategyName,
        IReadOnlyList<StrategyLeg> legs)
    {
        var lines = new List<string> { strategyName.Trim() };
        foreach (var leg in legs)
        {
            lines.Add(FormatLegLine(leg));
        }

        return lines;
    }

    private static string FormatLegLine(StrategyLeg leg)
    {
        if (leg.InstrumentType.Equals("OPTION", StringComparison.OrdinalIgnoreCase)
            && leg.Strike is > 0
            && !string.IsNullOrWhiteSpace(leg.OptionRight))
        {
            var strikeText = leg.Strike % 1 == 0
                ? leg.Strike.Value.ToString("0", CultureInfo.InvariantCulture)
                : leg.Strike.Value.ToString("0.##", CultureInfo.InvariantCulture);
            return $"{leg.Side} {leg.Underlying} {leg.OptionRight} {strikeText}";
        }

        return $"{leg.Side} {leg.Symbol} ({leg.InstrumentType})";
    }

    private static List<string> ValidateOptionLeg(
        StrategyLeg leg,
        IReadOnlyList<MarketContextSnapshot> context,
        string underlying)
    {
        var errors = new List<string>();
        if (leg.Price <= 0)
        {
            errors.Add("Option premium is not available.");
        }

        if (leg.Strike is null or <= 0)
        {
            errors.Add("Strike is missing.");
        }

        if (string.IsNullOrWhiteSpace(leg.OptionRight))
        {
            errors.Add("Option right (CE/PE) is missing.");
        }

        if (leg.Expiry is null)
        {
            errors.Add("Expiry is missing.");
        }
        else
        {
            var ist = IndiaStandardTime.Zone;
            var localToday = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist).DateTime);
            var legDate = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(leg.Expiry.Value, ist).DateTime);
            if (legDate < localToday)
            {
                errors.Add("Option expiry is in the past.");
            }
        }

        var spot = context.FirstOrDefault(x =>
            x.Symbol.Equals(underlying, StringComparison.OrdinalIgnoreCase)
            && (x.InstrumentType == "INDEX" || x.InstrumentType == "STOCK"));
        var spotLast = spot?.Last ?? 0;
        if (leg.Price > 0 && !OptionPremiumValidator.LooksLikeOptionPremium(leg.Price, spotLast))
        {
            errors.Add("Premium failed sanity check (may be spot, not option).");
        }

        return errors;
    }

    private static StrategyRecommendationOptionContractResponse Unavailable(
        string strategyId,
        string underlying,
        IReadOnlyList<string> errors,
        StrategyLiveRecommendation? rec = null) =>
        new(
            Available: false,
            Validated: false,
            ValidationErrors: errors,
            rec?.StrategyId ?? strategyId,
            rec?.StrategyName ?? strategyId,
            underlying,
            rec?.Direction ?? "",
            rec?.Headline ?? "",
            rec?.WhyNow ?? [],
            "",
            null,
            null,
            null,
            null,
            null,
            null,
            false,
            0,
            [],
            [],
            null);
}