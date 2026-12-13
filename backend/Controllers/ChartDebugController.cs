using Microsoft.AspNetCore.Mvc;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Controllers;

[ApiController]
[Route("api/chart")]
public sealed class ChartDebugController : ControllerBase
{
    private readonly MockMarketService _market;

    public ChartDebugController(MockMarketService market)
    {
        _market = market;
    }

    /// <summary>
    /// Candle dataset trace: Dhan REST → broker load → ChartAsync → payload aligned with Lightweight Charts input.
    /// </summary>
    [HttpGet("debug")]
    public async Task<ActionResult<ChartDebugResponse>> Debug(
        [FromQuery] string symbol = "NIFTY",
        [FromQuery] string interval = "5minute",
        [FromQuery] string depth = "full",
        CancellationToken ct = default)
    {
        var loadDepth = depth.ToLowerInvariant() switch
        {
            "fast" => ChartLoadDepth.Fast,
            "mid" => ChartLoadDepth.Mid,
            _ => ChartLoadDepth.Full,
        };

        var report = await _market.BuildChartDebugReportAsync(symbol, interval, loadDepth, ct);
        return report is null ? NotFound(new { message = $"Chart debug failed for '{symbol}'." }) : Ok(report);
    }
}