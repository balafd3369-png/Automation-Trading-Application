using Microsoft.AspNetCore.Mvc;
using TradeWithBeast.Broker;
using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;

namespace TradeWithBeast.Controllers;

[ApiController]
[Route("api/platform/chart-completeness")]
public sealed class PlatformChartCompletenessController : ControllerBase
{
    private readonly PlatformChartCompletenessService _completeness;
    private readonly SessionDataRecoveryService _recovery;
    private readonly ICandleStore _store;
    private readonly RedisChartSeriesCache _redis;
    private readonly IBrokerMarketClient _broker;

    public PlatformChartCompletenessController(
        PlatformChartCompletenessService completeness,
        SessionDataRecoveryService recovery,
        ICandleStore store,
        RedisChartSeriesCache redis,
        IBrokerMarketClient broker)
    {
        _completeness = completeness;
        _recovery     = recovery;
        _store        = store;
        _redis        = redis;
        _broker       = broker;
    }

    /// <summary>SQL-backed session bar count vs expected (last traded day by default).</summary>
    [HttpGet("{name}")]
    public async Task<IActionResult> Get(
        string name,
        [FromQuery] string interval = "5minute",
        [FromQuery] string? date = null,
        CancellationToken ct = default)
    {
        DateOnly? session = null;
        if (!string.IsNullOrWhiteSpace(date)
            && DateOnly.TryParse(date, out var parsed))
        {
            session = parsed;
        }

        var result = await _completeness.EvaluateLastSessionAsync(name, interval, session, ct);
        return Ok(new
        {
            result.Symbol,
            result.Interval,
            sessionDateIst = result.SessionDateIst.ToString("yyyy-MM-dd"),
            result.ExpectedBars,
            result.ActualBars,
            completenessPercent = result.CompletenessPercent,
            verdict = result.Verdict.ToString(),
            platformTrusted = ChartSessionCompleteness.PlatformChartTrusted(result.Verdict),
            result.Detail,
        });
    }

    /// <summary>Audit all platform index symbols for one interval (single session).</summary>
    [HttpGet("audit/indices")]
    public async Task<IActionResult> AuditIndices(
        [FromQuery] string interval = "5minute",
        CancellationToken ct = default)
    {
        var results = await _completeness.AuditSymbolsAsync(PlatformCandlePipeline.PlatformSymbols, interval, ct);
        return Ok(results.Select(r => new
        {
            r.Symbol,
            r.Interval,
            sessionDateIst = r.SessionDateIst.ToString("yyyy-MM-dd"),
            r.ExpectedBars,
            r.ActualBars,
            completenessPercent = r.CompletenessPercent,
            verdict = r.Verdict.ToString(),
            platformTrusted = ChartSessionCompleteness.PlatformChartTrusted(r.Verdict),
            r.Detail,
        }));
    }

    /// <summary>
    /// Multi-day audit: returns completeness for every (symbol × interval × session) for the last
    /// <paramref name="days"/> trading sessions across all platform symbols.
    /// <para>GET /api/platform/chart-completeness/audit/full?days=5&amp;interval=5minute</para>
    /// </summary>
    [HttpGet("audit/full")]
    public async Task<IActionResult> AuditFull(
        [FromQuery] int days = 5,
        [FromQuery] string? interval = null,
        CancellationToken ct = default)
    {
        var intervals = string.IsNullOrWhiteSpace(interval)
            ? new[] { "minute", "5minute", "15minute" }
            : new[] { interval };

        var results = await _completeness.AuditMultiDayAsync(
            PlatformCandlePipeline.PlatformSymbols,
            intervals,
            Math.Clamp(days, 1, 30),
            ct);

        var passCount = results.Count(r => r.Verdict == ChartCompletenessVerdict.Pass);
        var failCount = results.Count(r => r.Verdict == ChartCompletenessVerdict.Fail);
        var warnCount = results.Count(r => r.Verdict == ChartCompletenessVerdict.Warn);

        return Ok(new
        {
            summary = new
            {
                totalChecks = results.Count,
                passCount,
                warnCount,
                failCount,
                overallOk = failCount == 0 && warnCount == 0,
            },
            rows = results.Select(r => new
            {
                r.Symbol,
                r.Interval,
                sessionDateIst      = r.SessionDateIst.ToString("yyyy-MM-dd"),
                r.ExpectedBars,
                r.ActualBars,
                completenessPercent = r.CompletenessPercent,
                verdict             = r.Verdict.ToString(),
                platformTrusted     = ChartSessionCompleteness.PlatformChartTrusted(r.Verdict),
                r.Detail,
            }),
        });
    }

    /// <summary>
    /// Trigger a manual gap-repair pass.
    /// Audits the last <paramref name="days"/> sessions and backfills any incomplete sessions.
    /// <para>POST /api/platform/chart-completeness/repair?days=5</para>
    /// </summary>
    [HttpPost("repair")]
    public async Task<IActionResult> Repair(
        [FromQuery] int days = 5,
        CancellationToken ct = default)
    {
        var report = await _recovery.RunManualRecoveryAsync(Math.Clamp(days, 1, 30), ct);

        return Ok(new
        {
            summary = new
            {
                report.TotalSessions,
                report.PassCount,
                report.WarnCount,
                report.FailCount,
                report.RepairedCount,
                report.TotalRepairs,
                overallOk = report.FailCount == 0 && report.WarnCount == 0,
            },
            rows = report.Rows.Select(r => new
            {
                r.Symbol,
                r.Interval,
                sessionDateIst      = r.SessionDate.ToString("yyyy-MM-dd"),
                r.ExpectedBars,
                r.ActualBars,
                completenessPercent = r.CompletenessPercent,
                verdict             = r.Verdict.ToString(),
                r.Repaired,
                r.RepairError,
            }),
        });
    }

    /// <summary>
    /// Full trading-universe coverage report — shows gap-repair status for every symbol category.
    /// <para>GET /api/platform/chart-completeness/universe</para>
    /// </summary>
    [HttpGet("universe")]
    public IActionResult Universe()
    {
        return Ok(new
        {
            summary = new
            {
                totalBoardSymbols        = 71,
                platformTimescaleSymbols = 5,
                gapRepairActive          = true,
                gapRepairScope           = "NIFTY, BANKNIFTY, FINNIFTY, MIDCPNIFTY, NATURALGAS + live equities when PlatformEquityLiveEnabled=true",
                sensexStatus             = "Legacy Dhan REST — live fetch per request, no Timescale gap possible",
                optionsStatus            = "Legacy Dhan option chain — always live, no Timescale gap possible",
                equitiesStatus           = "Legacy Dhan REST (live per request). Gap-repair auto-extends when PlatformEquityLiveEnabled=true",
            },
            universe = new[]
            {
                new { Symbol = "NIFTY",      Category = "Index",     DataPath = "Platform-Timescale", GapRepair = true,  Note = "Full auto gap-repair: startup + every 20min + post-market 15:35" },
                new { Symbol = "BANKNIFTY",  Category = "Index",     DataPath = "Platform-Timescale", GapRepair = true,  Note = "Full auto gap-repair" },
                new { Symbol = "FINNIFTY",   Category = "Index",     DataPath = "Platform-Timescale", GapRepair = true,  Note = "Full auto gap-repair" },
                new { Symbol = "MIDCPNIFTY", Category = "Index",     DataPath = "Platform-Timescale", GapRepair = true,  Note = "Full auto gap-repair" },
                new { Symbol = "NATURALGAS", Category = "Commodity", DataPath = "Platform-Timescale", GapRepair = true,  Note = "Gap-repair active (PlatformCommodityLiveEnabled controls tick subscription)" },
                new { Symbol = "SENSEX",     Category = "Index",     DataPath = "Legacy-Dhan",        GapRepair = false, Note = "Live Dhan REST per request — always current, m.Stock BSE token unsupported" },
                new { Symbol = "65 Nifty50/BankNifty/FinNifty equities", Category = "Equity", DataPath = "Legacy-Dhan", GapRepair = false, Note = "Live Dhan REST per request. Gap-repair activates automatically if PlatformEquityLiveEnabled=true" },
                new { Symbol = "All option strikes", Category = "Options", DataPath = "Legacy-Dhan", GapRepair = false, Note = "Live broker option chain fetch — no storage, no gaps possible" },
            },
        });
    }

    /// <summary>
    /// Purge candles for a symbol. By default removes only mstock-historical bars (keeps live).
    /// Pass purgeAll=true to also remove live (mstock-worker) bars — use to reset corrupt live data.
    /// <para>DELETE /api/platform/chart-completeness/purge-historical?symbol=NIFTY&amp;purgeAll=false</para>
    /// </summary>
    [HttpDelete("purge-historical")]
    public async Task<IActionResult> PurgeHistorical(
        [FromQuery] string symbol,
        [FromQuery] string? interval = null,
        [FromQuery] bool purgeAll = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return BadRequest(new { error = "symbol is required" });
        }

        var intervals = string.IsNullOrWhiteSpace(interval)
            ? new[] { "minute", "5minute", "15minute" }
            : new[] { interval };

        var sources = purgeAll
            ? new[] { PlatformCandleSources.MStockHistorical, PlatformCandleSources.MStockWorker, PlatformCandleSources.DemoWorker, PlatformCandleSources.Seed }
            : new[] { PlatformCandleSources.MStockHistorical };

        var totalDeleted = 0;
        var sym = symbol.Trim().ToUpperInvariant();
        foreach (var iv in intervals)
        {
            var deleted = await _store.DeleteCandlesBySourcesAsync(sym, iv, sources, ct);
            totalDeleted += deleted;
            await _redis.InvalidateAsync(sym, iv, ct);
        }

        var kept = purgeAll ? "nothing" : "live (mstock-worker) bars";
        return Ok(new
        {
            symbol   = sym,
            intervals,
            purgeAll,
            deleted  = totalDeleted,
            message  = $"Removed {totalDeleted} bars. Kept: {kept}.",
        });
    }

    /// <summary>
    /// Probe a specific instrument token against m.Stock's historical API and return the last candle's close price.
    /// Use this to find which token returns the correct NIFTY 50 price (~25,900 range).
    /// <para>GET /api/platform/chart-completeness/probe-token?token=256265&amp;exchange=NSE</para>
    /// </summary>
    [HttpGet("probe-token")]
    public async Task<IActionResult> ProbeToken(
        [FromQuery] int token,
        [FromQuery] string exchange = "NSE",
        [FromQuery] string interval = "5minute",
        CancellationToken ct = default)
    {
        if (!_broker.HasSession)
        {
            return BadRequest(new { error = "m.Stock session required. Complete broker OTP login first." });
        }

        try
        {
            var ist = IndiaStandardTime.Zone;
            var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
            var toIst = new DateTimeOffset(
                DateTime.SpecifyKind(nowIst.Date.AddHours(15).AddMinutes(30), DateTimeKind.Unspecified),
                ist.GetUtcOffset(nowIst.Date.AddHours(15).AddMinutes(30)));
            var fromIst = toIst.AddDays(-3);

            var candles = await _broker.GetCandlesAsync(exchange, token, interval, fromIst, toIst, ct);

            if (candles.Count == 0)
            {
                return Ok(new { token, exchange, interval, barCount = 0, lastClose = (decimal?)null, lastTime = (string?)null, verdict = "NO_DATA" });
            }

            var last = candles[^1];
            var verdict = last.Close >= 25500m && last.Close <= 27000m ? "✅ CORRECT_RANGE (matches NIFTY 50)" : "❌ WRONG_RANGE";

            return Ok(new
            {
                token,
                exchange,
                interval,
                barCount  = candles.Count,
                lastClose = last.Close,
                lastOpen  = last.Open,
                lastHigh  = last.High,
                lastLow   = last.Low,
                lastTime  = last.Time.ToString("yyyy-MM-dd HH:mm:ss"),
                verdict,
            });
        }
        catch (Exception ex)
        {
            return Ok(new { token, exchange, interval, error = ex.Message });
        }
    }
}