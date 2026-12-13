namespace TradeWithBeast.Models;

public sealed record ZoneHealthRow(
    string Name,
    bool ZonesVerified,
    bool QuoteVerified,
    string ZoneSource,
    string? FailReason,
    string OracleSymbol,
    bool OracleZonesVerified,
    decimal TodayOpen,
    decimal YesterdayHigh,
    decimal YesterdayLow,
    decimal B2,
    decimal B1,
    decimal S1,
    decimal S2);

public sealed record ZoneHealthResponse(
    DateTimeOffset CheckedAt,
    string Feed,
    string NseOracleSymbol,
    string BseOracleSymbol,
    bool OracleHealthy,
    int VerifiedCount,
    int FailedCount,
    IReadOnlyList<ZoneHealthRow> Rows);