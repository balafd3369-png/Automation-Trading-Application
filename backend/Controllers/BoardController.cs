using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Logging;
using TradeWithBeast.Models;
using TradeWithBeast.Services;
using TradeWithBeast.Services.MarketData;

namespace TradeWithBeast.Controllers;

[ApiController]
[Route("api")]
public sealed class BoardController : ControllerBase
{
    private readonly MockMarketService _market;
    private readonly IChartHistoryProvider _chartHistory;
    private readonly ICandleStore _candleStore;
    private readonly EquitySymbolCatalog _symbolCatalog;
    private readonly ZoneStockAnalyzerService _zoneAnalyzer;
    private readonly ZoneAnalyzerDetailService _zoneDetail;
    private readonly GapAnalyzerService _gapAnalyzer;
    private readonly TrapFallFormationService _trapFall;
    private readonly ILogger<BoardController> _log;

    public BoardController(
        MockMarketService market,
        ZoneStockAnalyzerService zoneAnalyzer,
        ZoneAnalyzerDetailService zoneDetail,
        GapAnalyzerService gapAnalyzer,
        TrapFallFormationService trapFall,
        ILogger<BoardController> log,
        IChartHistoryProvider chartHistory,
        ICandleStore candleStore,
        EquitySymbolCatalog symbolCatalog)
    {
        _market = market;
        _zoneAnalyzer = zoneAnalyzer;
        _zoneDetail = zoneDetail;
        _gapAnalyzer = gapAnalyzer;
        _trapFall = trapFall;
        _log = log;
        _chartHistory = chartHistory;
        _candleStore = candleStore;
        _symbolCatalog = symbolCatalog;
    }

    [HttpGet("board")]
    public IActionResult GetBoard() => Ok(_market.Snapshot());

    /// <summary>Daily Sabo zone audit — oracle symbols, verified counts, failed rows.</summary>
    [HttpGet("board/zone-health")]
    public IActionResult GetZoneHealth() => Ok(_market.BuildZoneHealth());

    /// <summary>Today open vs B2/B1/S1/S2 — Select Stock board.</summary>
    [HttpGet("board/open-vs-zones")]
    public IActionResult GetOpenVsZones() =>
        Ok(OpenVsZonesBoardBuilder.Build(_market.Snapshot()));

    /// <summary>Live buy/sell/watch zone analyzer (Select Stock · Analyzer).</summary>
    [HttpGet("board/zone-analyzer")]
    public IActionResult GetZoneAnalyzer() =>
        Ok(_zoneAnalyzer.Analyze());

    /// <summary>Stock reversal radar — morning fade, failed opens, gap-down continuation.</summary>
    [HttpGet("board/reversal-scan")]
    public IActionResult GetReversalScan() =>
        Ok(StockReversalPatternScanner.Scan(_market.Snapshot()));

    /// <summary>Live trap-fall formation (week bias → B1 test → S1 break) for board + indices.</summary>
    [HttpGet("board/trap-fall-forming")]
    public IActionResult GetTrapFallForming() => Ok(_trapFall.Scan());

    /// <summary>Gap up/down analyzer — verified clues + live trade cards.</summary>
    [HttpGet("board/gap-analyzer")]
    public IActionResult GetGapAnalyzer() => Ok(_gapAnalyzer.Analyze());

    [HttpGet("board/zone-analyzer/detail")]
    public async Task<IActionResult> GetZoneAnalyzerDetail(
        [FromQuery] string name,
        [FromQuery] string patternId,
        [FromQuery] int lookbackDays = 90,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(patternId))
        {
            return BadRequest(new { message = "name and patternId are required." });
        }

        var detail = await _zoneDetail.GetDetailAsync(name.Trim(), patternId.Trim(), lookbackDays, ct);
        return detail is null ? NotFound() : Ok(detail);
    }

    [HttpGet("board/symbols/search")]
    public IActionResult SearchSymbols([FromQuery] string q, [FromQuery] int limit = 24)
    {
        if (string.IsNullOrWhiteSpace(q))
        {
            return Ok(Array.Empty<SymbolSearchHit>());
        }

        var hits = _market.SearchSymbols(q, Math.Clamp(limit, 1, 50));
        return Ok(hits);
    }

    [HttpPost("board/symbols/{name}/ensure")]
    public async Task<IActionResult> EnsureSymbol(string name, CancellationToken ct)
    {
        var snapshot = await _market.EnsureSymbolAsync(name, ct);
        return snapshot is null ? NotFound(new { message = $"Symbol '{name}' was not found on NSE EQ list." }) : Ok(snapshot);
    }

    [HttpGet("board/chart/{name}")]
    [OutputCache(PolicyName = ChartOutputCachePolicy.PolicyName)]
    public async Task<IActionResult> GetChart(
        string name,
        [FromQuery] string interval = "5minute",
        [FromQuery] string depth = "full",
        CancellationToken ct = default)
    {
        var requestId = ChartRequestAudit.ResolveRequestId(HttpContext);
        Response.Headers[ChartRequestAudit.CorrelationHeader] = requestId;
        var sw = Stopwatch.StartNew();
        var loadDepth = depth.ToLowerInvariant() switch
        {
            "fast" => ChartLoadDepth.Fast,
            "mid"  => ChartLoadDepth.Mid,
            _      => ChartLoadDepth.Full,
        };
        var chart = await _chartHistory.GetChartAsync(name, interval, loadDepth, ct);
        sw.Stop();
        if (chart is null)
        {
            ChartRequestAudit.LogGetChart(_log, requestId, name, interval, depth, StatusCodes.Status404NotFound, sw.ElapsedMilliseconds, null);
            return NotFound();
        }

        ChartRequestAudit.LogGetChart(_log, requestId, name, interval, depth, StatusCodes.Status200OK, sw.ElapsedMilliseconds, chart);
        ChartHttpCacheHeaders.Apply(Response, loadDepth, chart);
        return Ok(chart);
    }

    /// <summary>Zone lines that were valid for one historical IST trading session.</summary>
    [HttpGet("board/historical-zones/{name}")]
    public async Task<IActionResult> GetHistoricalZones(
        string name,
        [FromQuery] string date,
        CancellationToken ct = default)
    {
        if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var tradeDate))
        {
            return BadRequest(new { message = "date must use yyyy-MM-dd." });
        }

        if (tradeDate > NseCashSession.IstToday())
        {
            return BadRequest(new { message = "Historical zones cannot be calculated for a future date." });
        }
        if (tradeDate == NseCashSession.IstToday() && NseCashSession.IsLiveIntradayWindowNow())
        {
            return BadRequest(new { message = "The selected NSE session is still forming." });
        }

        var symbol = name.Trim().ToUpperInvariant();
        if (CommodityUniverse.IsCommodity(symbol) || !_symbolCatalog.Contains(symbol))
        {
            return NotFound(new { message = $"Unsupported NSE symbol '{symbol}'." });
        }
        var sessions = await _candleStore.ReadSessionOhlcAsync(symbol, tradeDate, 3, ct);
        var zones = HistoricalZoneCalculator.Build(symbol, tradeDate, sessions);
        if (zones is null)
        {
            return NotFound(new
            {
                message = $"Three complete stored trading sessions ending on {tradeDate:yyyy-MM-dd} are required.",
            });
        }
        return Ok(zones);
    }

    [HttpGet("board/option-chart")]
    public async Task<IActionResult> GetOptionChart(
        [FromQuery] string underlying,
        [FromQuery] DateTime expiry,
        [FromQuery] decimal strike,
        [FromQuery] string side,
        [FromQuery] string interval = "5minute",
        CancellationToken ct = default)
    {
        var chart = await _market.OptionChartAsync(underlying, expiry, strike, side, interval, ct);
        return chart is null
            ? NotFound(new { message = "Live broker data is unavailable for this option contract." })
            : Ok(chart);
    }

    [HttpGet("board/option-chain")]
    public async Task<IActionResult> GetOptionChain(
        [FromQuery] string underlying,
        [FromQuery] DateTime expiry,
        CancellationToken ct = default)
    {
        var chain = await _market.OptionChainAsync(underlying, expiry, ct);
        return Ok(chain);
    }
}
