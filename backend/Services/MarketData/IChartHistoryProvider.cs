using TradeWithBeast.Models;

namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Chart read boundary. Day 2: <see cref="LegacyCompositeChartHistoryProvider"/>.
/// Day 3+: platform provider behind <c>Chart:DataPlane</c>.
/// </summary>
public interface IChartHistoryProvider
{
    string ProviderName { get; }

    Task<ChartResponse?> GetChartAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default);

    /// <summary>History bars for symbol/interval (same source as chart payload).</summary>
    Task<IReadOnlyList<ChartBar>> GetHistoryAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default);

    Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default);
}