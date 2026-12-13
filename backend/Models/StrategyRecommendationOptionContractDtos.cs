namespace TradeWithBeast.Models;

public sealed record StrategyRecommendationLegDto(
    string InstrumentType,
    string Side,
    string Symbol,
    string Underlying,
    decimal? Strike,
    string? OptionRight,
    string? ExpiryYmd,
    decimal Premium,
    int Quantity);

public sealed record StrategyRecommendationOptionContractResponse(
    bool Available,
    bool Validated,
    IReadOnlyList<string> ValidationErrors,
    string StrategyId,
    string StrategyName,
    string Underlying,
    string Direction,
    string Headline,
    IReadOnlyList<string> Reason,
    string InstrumentType,
    string? Symbol,
    string? ExpiryYmd,
    decimal? Strike,
    string? OptionRight,
    decimal? Premium,
    int? Quantity,
    bool MultiLeg,
    int LegCount,
    IReadOnlyList<StrategyRecommendationLegDto> Legs,
    IReadOnlyList<string> StructureSummary,
    int? PrimaryLegIndex);