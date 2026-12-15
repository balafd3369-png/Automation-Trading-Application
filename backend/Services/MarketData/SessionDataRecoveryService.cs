using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;
using TradeWithBeast.Services;

namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Permanent gap-repair engine.
///
/// Responsibilities:
///   1. STARTUP RECOVERY  — Once broker session becomes available, audit the last
///      <see cref="LookbackTradingDays"/> sessions for every platform symbol × every interval.
///      Any session that is missing or below <see cref="RepairThresholdPercent"/>% complete is
///      automatically backfilled via <see cref="PlatformHistoryBackfillService"/>.
///
///   2. INTRA-SESSION REPAIR — Every <see cref="IntraSessionRepairIntervalMinutes"/> minutes
///      during market hours, re-audit today's session for all symbols and repair any gaps that
///      have accumulated (e.g. from a mid-session worker restart).
///
///   3. POST-MARKET SEAL — At 15:35 IST on every trading day, run a final completeness pass and
///      backfill anything still missing so the day's permanent record is complete before next day.
///
/// No manual intervention is required after this service is running.
/// </summary>
public sealed class SessionDataRecoveryService : BackgroundService
{
    // ── tunables ────────────────────────────────────────────────────────────────
    private const int LookbackTradingDays         = 5;   // sessions to audit at startup / on new session
    private const decimal RepairThresholdPercent  = 95m; // below this → backfill
    private const int IntraSessionRepairMinutes   = 20;  // how often to re-check mid-session
    private const int StartupBrokerWaitSeconds    = 90;  // initial wait for broker session at startup
    private const int BrokerPollIntervalSeconds   = 5;
    private const int DelayBetweenSymbolsMs       = 500; // throttle between broker calls

    private static readonly string[] Intervals = ["minute", "5minute", "15minute"];
    // 60-minute is intentionally excluded from automated repair — it derives from the above.

    // Symbols on the Legacy/Dhan chart path that do NOT use Timescale for intraday bars.
    // These are skipped by the Timescale repair loop — they are always served fresh from the
    // broker REST API so they cannot have persistent gaps.
    // SENSEX is excluded because m.Stock returns HTTP 400 for BSE instrument token 999901
    // historical data; Dhan serves SENSEX charts directly via its own endpoint.
    private static readonly HashSet<string> LegacyOnlySymbols =
        new(StringComparer.OrdinalIgnoreCase) { "SENSEX" };

    // ── dependencies ────────────────────────────────────────────────────────────
    private readonly IBrokerMarketClient          _broker;
    private readonly MStockSessionSignal          _sessionSignal;
    private readonly ICandleStore                 _store;
    private readonly PlatformHistoryBackfillService _backfill;
    private readonly PlatformCandlePipeline       _pipeline;
    private readonly ChartOptions                 _chartOptions;
    private readonly ILogger<SessionDataRecoveryService> _log;

    public SessionDataRecoveryService(
        IBrokerMarketClient broker,
        MStockSessionSignal sessionSignal,
        ICandleStore store,
        PlatformHistoryBackfillService backfill,
        PlatformCandlePipeline pipeline,
        IOptions<ChartOptions> chartOptions,
        ILogger<SessionDataRecoveryService> log)
    {
        _broker        = broker;
        _sessionSignal = sessionSignal;
        _store         = store;
        _backfill      = backfill;
        _pipeline      = pipeline;
        _chartOptions  = chartOptions.Value;
        _log           = log;
    }

    // ── main loop ───────────────────────────────────────────────────────────────

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Platform path must be configured for this service to have any effect.
        if (string.IsNullOrWhiteSpace(_chartOptions.TimescaleConnection))
        {
            _log.LogInformation(
                "[RECOVERY] TimescaleConnection is not configured — SessionDataRecoveryService is inactive.");
            return;
        }

        _log.LogInformation(
            "[RECOVERY] SessionDataRecoveryService started. " +
            "Waiting up to {WaitSec}s for broker session before startup backfill.",
            StartupBrokerWaitSeconds);

        // ── Phase 1: Startup recovery ────────────────────────────────────────
        await WaitForBrokerSessionAsync(stoppingToken);
        if (!stoppingToken.IsCancellationRequested)
        {
            await RunStartupRecoveryAsync(stoppingToken);
        }

        // ── Phase 2: Perpetual intra-session + post-market repair loop ───────
        // Also watches MStockSessionSignal: whenever a NEW m.Stock OTP login occurs
        // (at any time — market hours, weekend, after hours), immediately run a full
        // startup-style recovery so missed sessions are healed the moment a session arrives.
        var lastPostMarketSeal = DateOnly.MinValue;
        var lastSeenSignalVersion = _sessionSignal.Version;
        var lastIntraSessionPass = DateTimeOffset.MinValue;
        var gapRepairedThrough = DateTimeOffset.MinValue;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var nowIst = NseCashSession.IstNow();
                var todayIst = DateOnly.FromDateTime(nowIst.Date);
                var minutesNow = nowIst.Hour * 60 + nowIst.Minute;

                // ── NEW-SESSION trigger: fires any time a new m.Stock OTP login completes ──
                // This is the key fix: previously a login after the 90-second startup window
                // was silently ignored. Now every new session immediately triggers a full
                // 5-day backfill regardless of time or day (weekends, after-hours, etc.).
                var currentSignalVersion = _sessionSignal.Version;
                if (currentSignalVersion != lastSeenSignalVersion && _broker.HasSession)
                {
                    _log.LogInformation(
                        "[RECOVERY] New m.Stock session detected (signal v{Prev}→v{New}). " +
                        "Running full {Days}-day startup-style recovery to heal any missed sessions.",
                        lastSeenSignalVersion, currentSignalVersion, LookbackTradingDays);
                    lastSeenSignalVersion = currentSignalVersion;
                    await RunStartupRecoveryAsync(stoppingToken);
                    // Reset post-market seal so it re-runs for today if we're past 15:35.
                    lastPostMarketSeal = DateOnly.MinValue;
                    continue;
                }

                // Post-market seal: run once after 15:35 IST on each trading day.
                const int sealMinute = 15 * 60 + 35;
                if (minutesNow >= sealMinute
                    && NseCashSession.IsTradingDay(todayIst)
                    && lastPostMarketSeal != todayIst)
                {
                    _log.LogInformation("[RECOVERY] Running post-market seal pass for {Date}.", todayIst);
                    await RunRepairPassAsync(sessionDatesToCheck: [todayIst], "post-market-seal", stoppingToken);
                    lastPostMarketSeal = todayIst;
                }
                // Stream-gap repair: worker bars spanning a restart/reconnect are partial even though the
                // bar count looks complete, so re-fetch today from broker history once those buckets close.
                else if (TryGetPendingStreamGap(nowIst.DateTime, todayIst, gapRepairedThrough, out var gapUtc))
                {
                    _log.LogInformation(
                        "[RECOVERY] Live stream gap at {Gap:HH:mm:ss} IST — refreshing today's bars from broker history.",
                        TimeZoneInfo.ConvertTime(gapUtc, IndiaStandardTime.Zone));
                    await RunRepairPassAsync(sessionDatesToCheck: [todayIst], "stream-gap", stoppingToken, forceToday: true);
                    gapRepairedThrough = gapUtc;
                    lastIntraSessionPass = DateTimeOffset.UtcNow;
                }
                // Intra-session repair: every N minutes while market is open.
                else if (NseCashSession.IsLiveIntradayWindowNow()
                         && DateTimeOffset.UtcNow - lastIntraSessionPass >= TimeSpan.FromMinutes(IntraSessionRepairMinutes))
                {
                    _log.LogDebug("[RECOVERY] Intra-session gap repair pass starting.");
                    await RunRepairPassAsync(sessionDatesToCheck: [todayIst], "intra-session", stoppingToken);
                    lastIntraSessionPass = DateTimeOffset.UtcNow;
                }

                await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "[RECOVERY] Perpetual repair loop iteration failed; will retry.");
                await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            }
        }
    }

    // ── startup recovery ─────────────────────────────────────────────────────

    private async Task WaitForBrokerSessionAsync(CancellationToken ct)
    {
        var elapsed = 0;
        while (!_broker.HasSession && elapsed < StartupBrokerWaitSeconds && !ct.IsCancellationRequested)
        {
            await Task.Delay(TimeSpan.FromSeconds(BrokerPollIntervalSeconds), ct);
            elapsed += BrokerPollIntervalSeconds;
        }

        if (_broker.HasSession)
        {
            _log.LogInformation("[RECOVERY] Broker session available after {Sec}s.", elapsed);
        }
        else
        {
            _log.LogWarning(
                "[RECOVERY] Broker session not available after {Sec}s. " +
                "Startup backfill will be skipped — the perpetual loop will retry during market hours.",
                elapsed);
        }
    }

    private async Task RunStartupRecoveryAsync(CancellationToken ct)
    {
        if (!_broker.HasSession)
        {
            _log.LogWarning("[RECOVERY] Skipping startup recovery — no broker session.");
            return;
        }

        var sessionDates = GetPreviousTradingDays(LookbackTradingDays);
        _log.LogInformation(
            "[RECOVERY] Startup recovery: auditing {N} sessions ({From}→{To}) for {Symbols} symbols × {Intervals} intervals.",
            sessionDates.Count,
            sessionDates.FirstOrDefault(),
            sessionDates.LastOrDefault(),
            GetPlatformSymbols().Count,
            Intervals.Length);

        await RunRepairPassAsync(sessionDates, "startup-recovery", ct);

        // Warm Redis from the freshly backfilled Timescale data.
        await _pipeline.WarmPreloadAllAsync(ct);

        _log.LogInformation("[RECOVERY] Startup recovery complete.");
    }

    // ── core repair pass ─────────────────────────────────────────────────────

    /// <summary>
    /// For every symbol × interval × session in <paramref name="sessionDatesToCheck"/>,
    /// query Timescale for actual bar counts; backfill any session that is below threshold.
    /// </summary>
    private async Task RunRepairPassAsync(
        IReadOnlyList<DateOnly> sessionDatesToCheck,
        string passLabel,
        CancellationToken ct,
        bool forceToday = false)
    {
        if (!_broker.HasSession)
        {
            _log.LogDebug("[RECOVERY] {Pass} skipped — no broker session.", passLabel);
            return;
        }

        if (sessionDatesToCheck.Count == 0)
        {
            return;
        }

        var fromDate = sessionDatesToCheck.Min();
        var toDate   = sessionDatesToCheck.Max();

        var totalRepairs  = 0;
        var totalSkipped  = 0;
        var totalComplete = 0;

        foreach (var symbol in GetPlatformSymbols())
        {
            foreach (var interval in Intervals)
            {
                if (ct.IsCancellationRequested) return;
                try
                {
                    var repairs = await RepairSymbolIntervalAsync(
                        symbol, interval, fromDate, toDate, sessionDatesToCheck, passLabel, ct, forceToday);
                    totalRepairs  += repairs.Repaired;
                    totalSkipped  += repairs.Skipped;
                    totalComplete += repairs.AlreadyComplete;

                    if (repairs.Repaired > 0)
                    {
                        await Task.Delay(DelayBetweenSymbolsMs, ct);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _log.LogWarning(
                        ex,
                        "[RECOVERY] {Pass} repair failed for {Symbol}/{Interval}.",
                        passLabel, symbol, interval);
                }
            }
        }

        _log.LogInformation(
            "[RECOVERY] {Pass} done. Repaired={Repaired} AlreadyComplete={Complete} Skipped={Skipped}.",
            passLabel, totalRepairs, totalComplete, totalSkipped);
    }

    private async Task<(int Repaired, int AlreadyComplete, int Skipped)> RepairSymbolIntervalAsync(
        string symbol,
        string interval,
        DateOnly fromDate,
        DateOnly toDate,
        IReadOnlyList<DateOnly> sessionDatesToCheck,
        string passLabel,
        CancellationToken ct,
        bool forceToday = false)
    {
        var todayIst = DateOnly.FromDateTime(NseCashSession.IstNow().Date);

        // Pull actual bar counts from Timescale for the entire date range in one query.
        var actualCounts = await _store.GetSessionBarCountsAsync(symbol, interval, fromDate, toDate, ct);

        var repaired  = 0;
        var complete  = 0;
        var skipped   = 0;

        foreach (var sessionDate in sessionDatesToCheck)
        {
            if (!NseCashSession.IsTradingDay(sessionDate))
            {
                continue; // Skip holidays / weekends.
            }

            var actual   = actualCounts.TryGetValue(sessionDate, out var n) ? n : 0;
            var expected = ChartSessionCompleteness.ExpectedBarsForSession(interval, sessionDate);

            if (expected <= 0)
            {
                skipped++;
                continue;
            }

            var pct = expected > 0 ? 100m * actual / expected : 0m;

            if (pct >= RepairThresholdPercent && !(forceToday && sessionDate == todayIst))
            {
                complete++;
                _log.LogDebug(
                    "[RECOVERY] {Pass} {Symbol}/{Interval} {Date}: {Actual}/{Expected} ({Pct:F1}%) — OK.",
                    passLabel, symbol, interval, sessionDate, actual, expected, pct);
                continue;
            }

            // Session is incomplete — trigger backfill.
            _log.LogWarning(
                "[RECOVERY] {Pass} {Symbol}/{Interval} {Date}: {Actual}/{Expected} ({Pct:F1}%) — REPAIRING.",
                passLabel, symbol, interval, sessionDate, actual, expected, pct);

            // Compute lookback that covers exactly this session date.
            var daysBack     = Math.Max(2, (int)(todayIst.DayNumber - sessionDate.DayNumber) + 2);
            // Cap at 30; for very old sessions the user should run a manual deep backfill.
            daysBack = Math.Min(daysBack, 30);

            var request = new PlatformHistoryBackfillRequest(
                Symbol:                  symbol,
                Interval:                interval,
                LookbackCalendarDays:    daysBack,
                ClearSyntheticBeforeWarm: true);

            var result = await _backfill.RunAsync(request, ct);

            if (result.Success)
            {
                repaired++;
                _log.LogInformation(
                    "[RECOVERY] {Pass} repaired {Symbol}/{Interval} {Date}: fetched={Fetched} upserted={Upserted}.",
                    passLabel, symbol, interval, sessionDate, result.Fetched, result.Upserted);
            }
            else
            {
                _log.LogWarning(
                    "[RECOVERY] {Pass} backfill failed for {Symbol}/{Interval} {Date}: {Error}",
                    passLabel, symbol, interval, sessionDate, result.Error);
                skipped++;
            }
        }

        return (repaired, complete, skipped);
    }

    // ── helpers ───────────────────────────────────────────────────────────────

    private static bool TryGetPendingStreamGap(
        DateTime nowIst,
        DateOnly todayIst,
        DateTimeOffset gapRepairedThrough,
        out DateTimeOffset gapUtc)
    {
        gapUtc = StreamCoverageTracker.LastGapUtc;
        var gapIst = TimeZoneInfo.ConvertTime(gapUtc, IndiaStandardTime.Zone).DateTime;
        return IsStreamGapRepairDue(gapIst, nowIst, todayIst, gapUtc > gapRepairedThrough);
    }

    /// <summary>
    /// A gap needs a forced refresh when it fell inside today's cash session and the 15-minute bucket containing it
    /// (the widest repaired interval) has closed, plus a minute for the broker to publish that bar.
    /// </summary>
    internal static bool IsStreamGapRepairDue(DateTime gapIst, DateTime nowIst, DateOnly todayIst, bool notYetRepaired)
    {
        if (!notYetRepaired || !NseCashSession.IsTradingDay(todayIst) || DateOnly.FromDateTime(gapIst) != todayIst)
        {
            return false;
        }

        var sessionOpen = gapIst.Date.AddHours(9).AddMinutes(15);
        var sessionClose = gapIst.Date.AddHours(15).AddMinutes(30);
        if (gapIst <= sessionOpen || gapIst >= sessionClose)
        {
            return false;
        }

        var bucketStart = gapIst.Date.AddMinutes(Math.Floor(gapIst.TimeOfDay.TotalMinutes / 15) * 15);
        return nowIst >= bucketStart.AddMinutes(16);
    }

    /// <summary>
    /// All symbols whose intraday candles are stored in Timescale and therefore need gap repair.
    /// Includes:
    ///   - Core platform indices (NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY, NATURALGAS)
    ///   - Any equities enabled in the Platform live pipeline (when PlatformEquityLiveEnabled=true)
    /// Excludes symbols on the Legacy/Dhan-only path (e.g. SENSEX) since they are served fresh
    /// per-request and cannot have Timescale gaps.
    /// Options are always live-fetched and are never stored in Timescale — no repair needed.
    /// </summary>
    private IReadOnlyList<string> GetPlatformSymbols()
    {
        var symbols = new List<string>(PlatformCandlePipeline.PlatformSymbols);

        // Include equities that are live on the Platform pipeline.
        var liveEquities = PlatformEquityLiveSupport.GetLiveEquitySymbols(_chartOptions);
        foreach (var eq in liveEquities)
        {
            if (!LegacyOnlySymbols.Contains(eq) && !symbols.Contains(eq, StringComparer.OrdinalIgnoreCase))
            {
                symbols.Add(eq);
            }
        }

        return symbols;
    }

    /// <summary>
    /// Returns up to <paramref name="count"/> most recent trading days (including today if it
    /// is a trading day and the session has started or closed).
    /// </summary>
    private static List<DateOnly> GetPreviousTradingDays(int count)
    {
        var result = new List<DateOnly>(count);
        var cursor = NseCashSession.IstNow();
        var date   = DateOnly.FromDateTime(cursor.Date);

        // Include today only if the session has opened (past 09:15 IST).
        var minutesNow = cursor.Hour * 60 + cursor.Minute;
        if (!NseCashSession.IsTradingDay(date) || minutesNow < 9 * 60 + 15)
        {
            date = date.AddDays(-1);
        }

        for (var i = 0; i < count * 3 && result.Count < count; i++)
        {
            if (NseCashSession.IsTradingDay(date))
            {
                result.Add(date);
            }

            date = date.AddDays(-1);
        }

        result.Reverse(); // Oldest first.
        return result;
    }

    // ── public surface for manual trigger ────────────────────────────────────

    /// <summary>
    /// Manually trigger a full recovery pass (called from admin HTTP endpoint).
    /// Returns a summary of what was repaired.
    /// </summary>
    public async Task<SessionRecoveryReport> RunManualRecoveryAsync(
        int lookbackDays,
        CancellationToken ct)
    {
        var sessionDates = GetPreviousTradingDays(Math.Clamp(lookbackDays, 1, 30));
        var fromDate     = sessionDates.Count > 0 ? sessionDates[0] : NseCashSession.IstToday();
        var toDate       = sessionDates.Count > 0 ? sessionDates[^1] : NseCashSession.IstToday();

        var auditRows    = new List<SessionAuditRow>();
        var totalRepairs = 0;

        // GetPlatformSymbols() is now an instance method covering indices + live equities.
        foreach (var symbol in GetPlatformSymbols())
        {
            foreach (var interval in Intervals)
            {
                if (ct.IsCancellationRequested) break;

                var actualCounts = await _store.GetSessionBarCountsAsync(symbol, interval, fromDate, toDate, ct);

                foreach (var sessionDate in sessionDates)
                {
                    if (!NseCashSession.IsTradingDay(sessionDate)) continue;

                    var actual   = actualCounts.TryGetValue(sessionDate, out var n) ? n : 0;
                    var expected = ChartSessionCompleteness.ExpectedBarsForSession(interval, sessionDate);
                    var pct      = expected > 0 ? Math.Round(100m * actual / expected, 1) : 0m;
                    var verdict  = pct >= RepairThresholdPercent
                        ? ChartCompletenessVerdict.Pass
                        : pct >= 80m
                            ? ChartCompletenessVerdict.Warn
                            : ChartCompletenessVerdict.Fail;

                    string? repairError = null;
                    var repaired = false;

                    if (verdict != ChartCompletenessVerdict.Pass && _broker.HasSession)
                    {
                        var daysBack = Math.Max(2, (int)(NseCashSession.IstToday().DayNumber - sessionDate.DayNumber) + 2);
                        daysBack = Math.Min(daysBack, 30);

                        var result = await _backfill.RunAsync(new PlatformHistoryBackfillRequest(
                            Symbol: symbol,
                            Interval: interval,
                            LookbackCalendarDays: daysBack,
                            ClearSyntheticBeforeWarm: true), ct);

                        repaired     = result.Success;
                        repairError  = result.Error;
                        if (repaired) totalRepairs++;
                    }

                    auditRows.Add(new SessionAuditRow(
                        symbol, interval, sessionDate, expected, actual,
                        pct, verdict, repaired, repairError));
                }
            }
        }

        // Warm Redis after all repairs.
        if (totalRepairs > 0)
        {
            await _pipeline.WarmPreloadAllAsync(ct);
        }

        return new SessionRecoveryReport(auditRows, totalRepairs);
    }
}

// ── result models ────────────────────────────────────────────────────────────────

public sealed record SessionAuditRow(
    string Symbol,
    string Interval,
    DateOnly SessionDate,
    int ExpectedBars,
    int ActualBars,
    decimal CompletenessPercent,
    ChartCompletenessVerdict Verdict,
    bool Repaired,
    string? RepairError);

public sealed record SessionRecoveryReport(
    IReadOnlyList<SessionAuditRow> Rows,
    int TotalRepairs)
{
    public int TotalSessions => Rows.Count;
    public int PassCount     => Rows.Count(r => r.Verdict == ChartCompletenessVerdict.Pass && !r.Repaired);
    public int WarnCount     => Rows.Count(r => r.Verdict == ChartCompletenessVerdict.Warn && !r.Repaired);
    public int FailCount     => Rows.Count(r => r.Verdict == ChartCompletenessVerdict.Fail && !r.Repaired);
    public int RepairedCount => Rows.Count(r => r.Repaired);
}
