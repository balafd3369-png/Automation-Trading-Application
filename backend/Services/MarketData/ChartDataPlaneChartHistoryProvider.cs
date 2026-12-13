using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services.MarketData;

/// <summary>Routes chart reads to Legacy or Platform provider per <see cref="ChartOptions.DataPlane"/>.</summary>
public sealed class ChartDataPlaneChartHistoryProvider : IChartHistoryProvider
{
    private readonly ChartOptions _options;
    private readonly LegacyCompositeChartHistoryProvider _legacy;
    private readonly RedisTimescaleChartHistoryProvider _platform;
    private readonly PlatformChartCompletenessService _completeness;
    private readonly PlatformHistoryBackfillService _backfill;
    private readonly ILogger<ChartDataPlaneChartHistoryProvider> _log;

    // Track in-flight background backfills to avoid duplicate concurrent repairs.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _repairInFlight
        = new(StringComparer.OrdinalIgnoreCase);

    public ChartDataPlaneChartHistoryProvider(
        IOptions<ChartOptions> options,
        LegacyCompositeChartHistoryProvider legacy,
        RedisTimescaleChartHistoryProvider platform,
        PlatformChartCompletenessService completeness,
        PlatformHistoryBackfillService backfill,
        ILogger<ChartDataPlaneChartHistoryProvider> log)
    {
        _options = options.Value;
        _legacy = legacy;
        _platform = platform;
        _completeness = completeness;
        _backfill = backfill;
        _log = log;
    }

    public string ProviderName =>
        _options.IsPlatformDataPlane ? _platform.ProviderName : _legacy.ProviderName;

    private IChartHistoryProvider Active =>
        _options.IsPlatformDataPlane ? _platform : _legacy;

    public async Task<ChartResponse?> GetChartAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default)
    {
        // MCX commodities have no Dhan/Legacy fallback: always route to Platform regardless of DataPlane.
        if (CommodityUniverse.IsCommodity(name))
        {
            _log.LogDebug(
                "[PLATFORM-CHART-READ] MCX commodity {Symbol}/{Interval} routing directly to Platform (no Legacy fallback).",
                name, interval);
            return await _platform.GetChartAsync(name, interval, depth, cancellationToken);
        }

        if (!_options.IsPlatformDataPlane)
        {
            return await _legacy.GetChartAsync(name, interval, depth, cancellationToken);
        }

        // NOTE: Dhan-index routing removed.
        // Previously NSE/BSE indices (NIFTY, BANKNIFTY, etc.) were always routed to Legacy
        // because Dhan provided full-session intraday from 09:15 while Platform only had bars
        // from WebSocket connection time.  Now that Dhan is not the active display broker and
        // PlatformHistoryBackfillService fills historical gaps from the m.Stock API, the
        // Platform (TimescaleDB) path is authoritative for all symbols including indices.
        // The PlatformChartCompletenessService + background repair handle any session gaps.

        if (interval.Equals("day", StringComparison.OrdinalIgnoreCase))
        {
            var daily = await _platform.GetChartAsync(name, interval, depth, cancellationToken);
            return daily ?? await _legacy.GetChartAsync(name, interval, depth, cancellationToken);
        }

        var completeness = await _completeness.EvaluateLastSessionAsync(name, interval, cancellationToken: cancellationToken);
        var trusted = ChartSessionCompleteness.PlatformChartTrusted(completeness.Verdict);
        if (!trusted)
        {
            var pilot = PlatformEquityLiveSupport.IsLivePlatformSymbol(name, _options);
            var historical = pilot
                && await _completeness.HasMultiDayHistoricalDepthAsync(name, interval, cancellationToken);
            if (!historical)
            {
                _log.LogWarning(
                    "Platform chart blocked ({Verdict}): {Detail} — using Legacy chart path. Scheduling background repair.",
                    completeness.Verdict,
                    completeness.Detail);

                // Schedule a background repair so the NEXT chart request will use the
                // complete Platform path.  Fire-and-forget; deduped per symbol+interval key.
                TriggerBackgroundRepair(name, interval);

                var legacy = await _legacy.GetChartAsync(name, interval, depth, cancellationToken);
                return legacy;
            }

            _log.LogWarning(
                "[PLATFORM-CHART-READ] Timescale multi-day history for {Symbol} despite session {Verdict}: {Detail}",
                name,
                completeness.Verdict,
                completeness.Detail);
        }

        var platform = await _platform.GetChartAsync(name, interval, depth, cancellationToken);
        return platform ?? await _legacy.GetChartAsync(name, interval, depth, cancellationToken);
    }

    public Task<IReadOnlyList<ChartBar>> GetHistoryAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken cancellationToken = default)
        => Active.GetHistoryAsync(name, interval, depth, cancellationToken);

    public Task<bool> HealthCheckAsync(CancellationToken cancellationToken = default)
        => Active.HealthCheckAsync(cancellationToken);

    // ── background repair ───────────────────────────────────────────────────

    /// <summary>
    /// Fire-and-forget a backfill for <paramref name="symbol"/>/<paramref name="interval"/>.
    /// Deduplicates: only one concurrent repair per symbol+interval key.
    /// </summary>
    private void TriggerBackgroundRepair(string symbol, string interval)
    {
        var key = $"{symbol.ToUpperInvariant()}:{interval}";
        if (!_repairInFlight.TryAdd(key, 0))
        {
            _log.LogDebug(
                "[REPAIR-TRIGGER] Backfill already in-flight for {Symbol}/{Interval} — skipping duplicate.",
                symbol, interval);
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                _log.LogInformation(
                    "[REPAIR-TRIGGER] Background backfill starting for {Symbol}/{Interval}.",
                    symbol, interval);

                var request = new PlatformHistoryBackfillRequest(
                    Symbol:                   symbol,
                    Interval:                 interval,
                    LookbackCalendarDays:     7,
                    ClearSyntheticBeforeWarm: true);

                var result = await _backfill.RunAsync(request, CancellationToken.None);

                if (result.Success)
                {
                    _log.LogInformation(
                        "[REPAIR-TRIGGER] Background backfill complete for {Symbol}/{Interval}: fetched={F} upserted={U}.",
                        symbol, interval, result.Fetched, result.Upserted);
                }
                else
                {
                    _log.LogWarning(
                        "[REPAIR-TRIGGER] Background backfill failed for {Symbol}/{Interval}: {Error}",
                        symbol, interval, result.Error);
                }
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "[REPAIR-TRIGGER] Background backfill threw for {Symbol}/{Interval}.", symbol, interval);
            }
            finally
            {
                _repairInFlight.TryRemove(key, out _);
            }
        });
    }
}