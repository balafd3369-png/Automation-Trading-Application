using Microsoft.AspNetCore.Mvc;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Controllers;

[ApiController]
[Route("api/strategies")]
public sealed class StrategiesController : ControllerBase
{
    private readonly StrategyRecommendationEngine _feed;
    private readonly StrategyRecommendationOptionBridge _optionBridge;

    public StrategiesController(
        StrategyRecommendationEngine feed,
        StrategyRecommendationOptionBridge optionBridge)
    {
        _feed = feed;
        _optionBridge = optionBridge;
    }

    [HttpGet]
    public IActionResult List() => Ok(StrategyCatalog.All());

    [HttpGet("feed")]
    public IActionResult Feed(CancellationToken ct) => Ok(_feed.BuildFeed(ct));

    /// <summary>
    /// Resolves the feed card to an option contract (same builder as paper take-strategy) for trade tickets.
    /// </summary>
    [HttpGet("recommendation-contract")]
    public async Task<IActionResult> RecommendationContract(
        [FromQuery] string strategyId,
        [FromQuery] string underlying,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(strategyId) || string.IsNullOrWhiteSpace(underlying))
        {
            return BadRequest(new { message = "strategyId and underlying are required." });
        }

        var result = await _optionBridge.ResolveAsync(strategyId, underlying, ct);
        return Ok(result);
    }

    /// <summary>Monitor vs paper-auto rollout for zone board strategies (from 90d backtest policy).</summary>
    [HttpGet("rollout")]
    public IActionResult Rollout() => Ok(ZoneStrategyRollout.BuildSnapshot());

    [HttpGet("{id}")]
    public IActionResult Get(string id)
    {
        var entry = StrategyCatalog.Find(id);
        return entry is null ? NotFound() : Ok(entry);
    }
}
