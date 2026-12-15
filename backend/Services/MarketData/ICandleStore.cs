namespace TradeWithBeast.Services.MarketData;

public interface ICandleStore
{
    Task EnsureSchemaAsync(CancellationToken cancellationToken = default);

    Task UpsertCandlesAsync(IReadOnlyList<PlatformCandleRow> rows, CancellationToken cancellationToken = default);

    /// <summary>Upsert broker historical rows; does not overwrite live <c>mstock-worker</c> bars.</summary>
    Task UpsertHistoricalCandlesAsync(IReadOnlyList<PlatformCandleRow> rows, CancellationToken cancellationToken = default);

    Task<int> DeleteCandlesBySourcesAsync(
        string symbol,
        string interval,
        IReadOnlyList<string> sources,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PlatformCandleRow>> ReadCandlesAsync(
        string symbol,
        string interval,
        int maxBars,
        CancellationToken cancellationToken = default);

    Task<int> CountBarsForIstDateAsync(
        string symbol,
        string interval,
        DateOnly istDate,
        CancellationToken cancellationToken = default);

    /// <summary>Total stored bars and distinct IST session dates (multi-day depth probe).</summary>
    Task<(int TotalBars, int DistinctSessionDays)> CountStoredDepthAsync(
        string symbol,
        string interval,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns a dictionary of IST date → actual bar count for every session in the given range.
    /// Sessions with zero bars are NOT included; callers must cross-reference expected trading days.
    /// </summary>
    Task<IReadOnlyDictionary<DateOnly, int>> GetSessionBarCountsAsync(
        string symbol,
        string interval,
        DateOnly fromDateIst,
        DateOnly toDateIst,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Per symbol: first open and latest close of the NSE cash session on <paramref name="istDate"/>,
    /// plus the last close before that session. Symbols without bars that day are omitted.
    /// </summary>
    Task<IReadOnlyDictionary<string, StoredSessionSnapshot>> ReadSessionSnapshotsAsync(
        DateOnly istDate,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns up to <paramref name="maxSessions"/> stored IST trading sessions ending on
    /// <paramref name="throughDate"/>, oldest first. One best available interval is used per day.
    /// </summary>
    Task<IReadOnlyList<StoredSessionOhlc>> ReadSessionOhlcAsync(
        string symbol,
        DateOnly throughDate,
        int maxSessions,
        CancellationToken cancellationToken = default);
}

public sealed record StoredSessionSnapshot(
    decimal Open,
    decimal Close,
    DateTimeOffset LastBarUtc,
    decimal PreviousClose);

public sealed record StoredSessionOhlc(
    DateOnly TradeDate,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close);