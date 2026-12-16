using Microsoft.AspNetCore.Mvc;
using TradeWithBeast.Authorization;
using TradeWithBeast.Broker;
using TradeWithBeast.Models;
using TradeWithBeast.Services;

namespace TradeWithBeast.Controllers;

[ApiController]
[Route("api/paper-agent")]
public sealed class PaperAgentController : ControllerBase
{
    private readonly PaperTradingAgent _agent;
    private readonly ManualTradingService _manual;
    private readonly TradeHistoryStore _history;
    private readonly MockMarketService _market;
    private readonly ZoneBoardBrokerOptionPremiumService _optionPremiums;
    private readonly PaperStrategySwitchStore _switches;
    private readonly TradingSafetyStore _audit;
    private readonly ICurrentUserAccessor _user;

    public PaperAgentController(
        PaperTradingAgent agent,
        ManualTradingService manual,
        TradeHistoryStore history,
        MockMarketService market,
        ZoneBoardBrokerOptionPremiumService optionPremiums,
        PaperStrategySwitchStore switches,
        TradingSafetyStore audit,
        ICurrentUserAccessor user)
    {
        _agent = agent;
        _manual = manual;
        _history = history;
        _market = market;
        _optionPremiums = optionPremiums;
        _switches = switches;
        _audit = audit;
        _user = user;
    }

    [HttpGet]
    public IActionResult Get() => Ok(_agent.Snapshot());

    [HttpGet("strategy-switches")]
    public IActionResult StrategySwitches() => Ok(_switches.List());

    [HttpPost("strategy-switches")]
    [AdminAuthorize]
    public IActionResult SetStrategySwitch([FromBody] PaperStrategySwitchRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.StrategyCode))
        {
            return BadRequest(new { message = "Strategy code is required." });
        }

        var actor = _user.UserId ?? "admin";
        var updated = _agent.SetStrategySwitch(request.StrategyCode.Trim(), request.Enabled, actor);
        if (updated is null)
        {
            return NotFound(new { message = $"Unknown paper strategy '{request.StrategyCode}'." });
        }

        _audit.AppendGateAudit(
            request.Enabled ? "PAPER_STRATEGY_ON" : "PAPER_STRATEGY_OFF",
            updated.StrategyCode,
            actor);
        return Ok(updated);
    }

    [HttpPost("command")]
    [AdminAuthorize]
    public async Task<IActionResult> Command(
        [FromBody] PaperAgentCommandRequest request,
        CancellationToken ct)
    {
        return Ok(await _agent.HandleCommandAsync(request.Message, ct));
    }

    [HttpPost("take-strategy")]
    [AdminAuthorize]
    public IActionResult TakeStrategy([FromBody] TakeStrategyPaperTradeRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Strategy) || string.IsNullOrWhiteSpace(request.Underlying))
        {
            return BadRequest(new { message = "Strategy and underlying are required." });
        }

        var catalogId = StrategyRecommendationEngine.MapStrategyCode(request.Strategy.Trim());
        var strategyCode = StrategyRecommendationEngine.StrategyCodeFromCatalog(catalogId);
        return Ok(_agent.RequestStrategyPaperTrade(strategyCode, request.Underlying.Trim()));
    }

    [HttpGet("history")]
    public IActionResult History([FromQuery] string range = "1m")
    {
        return Ok(_history.Query(range, DateTimeOffset.UtcNow));
    }

    [HttpGet("decisions")]
    public IActionResult Decisions()
    {
        var snapshot = _agent.Snapshot();
        return Ok(snapshot.RecentDecisions ?? []);
    }

    [HttpGet("market-context")]
    public IActionResult MarketContext()
    {
        var snapshot = _agent.Snapshot();
        return Ok(new { snapshot.MarketRegime, Symbols = snapshot.MarketContext ?? [] });
    }

    [HttpGet("positions")]
    public IActionResult Positions()
    {
        var snapshot = _agent.Snapshot();
        return Ok(new { snapshot.PendingTrade, snapshot.Positions });
    }

    [HttpGet("events")]
    public IActionResult Events([FromQuery] int limit = 50) =>
        Ok(_history.RecentEvents(limit));

    [HttpGet("trades")]
    public IActionResult Trades([FromQuery] string range = "1m", [FromQuery] string? from = null, [FromQuery] string? to = null)
    {
        _manual.RefreshOpenPaperMarks();
        var capitalPerTrade = _agent.AllocatedCapitalPerTrade();
        if (!string.IsNullOrWhiteSpace(from))
        {
            return Ok(_history.QueryPaperTradesForIstDates(from, to, DateTimeOffset.UtcNow, capitalPerTrade));
        }

        return Ok(_history.QueryPaperTrades(range, DateTimeOffset.UtcNow, capitalPerTrade));
    }

    [HttpGet("strategy-track-record")]
    public IActionResult StrategyTrackRecord() =>
        Ok(_history.QueryStrategyTrackRecord(DateTimeOffset.UtcNow));

    [HttpGet("performance")]
    public IActionResult Performance() =>
        Ok(_agent.Snapshot().Performance);

    [HttpGet("backtest/zone-rejection/{name}")]
    public async Task<IActionResult> ZoneRejectionBacktest(string name, CancellationToken ct)
    {
        var board = _market.Snapshot();
        var symbol = board.Symbols.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (symbol is null)
        {
            return NotFound();
        }

            var chart = await _market.ChartAsync(name, "15minute", ct);
        if (chart is null)
        {
            return NotFound(new { message = "Chart data unavailable for backtest." });
        }

        var result = ZoneBoardPattern.BacktestB1RejectionShort(name, chart.Candles);
        return Ok(new
        {
            result,
            qualifies = ZoneRejectionPattern.QualifiesForUserRecommendation(
                new ZoneRejectionBacktestResult(
                    result.Symbol,
                    result.Pattern,
                    result.Samples,
                    result.Wins,
                    result.Losses,
                    result.WinRatePercent,
                    result.AvgRewardPoints,
                    result.AvgRiskPoints)),
            minWinRate = ZoneRejectionPattern.MinWinRateToRecommend,
            minSamples = ZoneRejectionPattern.MinBacktestSamples,
        });
    }

    [HttpGet("backtest/zone-board/{name}")]
    public async Task<IActionResult> ZoneBoardBacktest(string name, [FromQuery] int lookbackDays = 90, CancellationToken ct = default)
    {
        var board = _market.Snapshot();
        if (board.Symbols.All(x => !x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return NotFound();
        }

        lookbackDays = Math.Clamp(lookbackDays, 7, 365);
        var chart = await _market.ChartForBacktestAsync(name, ZoneBoardPattern.ChartInterval, lookbackDays, ct);
        if (chart is null)
        {
            return NotFound(new { message = "Chart data unavailable for zone board backtest." });
        }

        var candles = chart.Candles;
        var ist = IndiaStandardTime.Zone;
        var sessionDays = candles
            .Select(c => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(c.Time), ist).Date)
            .Distinct()
            .Count();

        static bool Qualifies(ZoneBoardPattern.ZoneBoardBacktestResult r) =>
            ZoneBoardPattern.Qualifies(r);

        var b1BreakLong = ZoneBoardPattern.BacktestB1BreakLong(name, candles);
        var s1BreakShort = ZoneBoardPattern.BacktestS1BreakShort(name, candles);
        var s2BounceLong = ZoneBoardPattern.BacktestS2BounceLong(name, candles);
        var b1RejectShort = ZoneBoardPattern.BacktestB1RejectionShort(name, candles);

        return Ok(new
        {
            interval = ZoneBoardPattern.ChartInterval,
            lookbackDays,
            candleCount = candles.Count,
            sessionDays,
            fromUtc = candles.Count > 0 ? DateTimeOffset.FromUnixTimeSeconds(candles[0].Time) : (DateTimeOffset?)null,
            toUtc = candles.Count > 0 ? DateTimeOffset.FromUnixTimeSeconds(candles[^1].Time) : (DateTimeOffset?)null,
            b1BreakLong,
            s1BreakShort,
            s2BounceLong,
            b1RejectShort,
            qualifies = new
            {
                b1BreakLong = Qualifies(b1BreakLong),
                s1BreakShort = Qualifies(s1BreakShort),
                s2BounceLong = Qualifies(s2BounceLong),
                b1RejectShort = Qualifies(b1RejectShort),
            },
            minWinRate = ZoneBoardPattern.MinWinRateToRecommend,
            minSamples = ZoneBoardPattern.MinBacktestSamples,
        });
    }

    [HttpGet("backtest/zone-board/{name}/trades")]
    public async Task<IActionResult> ZoneBoardTradeJournal(
        string name,
        [FromQuery] int lookbackDays = 60,
        [FromQuery] string pattern = "all",
        CancellationToken ct = default)
    {
        var journal = await LoadZoneBoardTradeJournalAsync(name, lookbackDays, pattern, ct);
        if (journal is null)
        {
            return NotFound();
        }

        var (trades, lookback, patternNorm) = journal.Value;
        return Ok(new
        {
            symbol = name,
            interval = ZoneBoardPattern.ChartInterval,
            lookbackDays = lookback,
            pattern = patternNorm,
            playbook = ZoneBoardTradePlaybook.Summary,
            tradeCount = trades.Count,
            trades,
        });
    }

    [HttpGet("backtest/zone-board/{name}/trades.csv")]
    public async Task<IActionResult> DownloadZoneBoardTradeJournalCsv(
        string name,
        [FromQuery] int lookbackDays = 60,
        [FromQuery] string pattern = "all",
        CancellationToken ct = default)
    {
        var journal = await LoadZoneBoardTradeJournalAsync(name, lookbackDays, pattern, ct);
        if (journal is null)
        {
            return NotFound();
        }

        var (trades, lookback, _) = journal.Value;
        var csv = await ZoneBoardTradeJournalCsv.ToCsvAsync(trades, _optionPremiums, ct);
        var fileName =
            $"zone-backtest-{name.ToUpperInvariant()}-{lookback}d-{DateTime.UtcNow:yyyyMMdd}.csv";
        return File(
            new System.Text.UTF8Encoding(true).GetBytes(csv),
            "text/csv; charset=utf-8",
            fileName);
    }

    [HttpGet("backtest/zone-board/trades-all-indices.csv")]
    public async Task<IActionResult> DownloadZoneBoardTradeJournalAllIndicesCsv(
        [FromQuery] int lookbackDays = 60,
        [FromQuery] string pattern = "all",
        CancellationToken ct = default)
    {
        lookbackDays = Math.Clamp(lookbackDays, 7, 365);
        var all = new List<ZoneBoardPattern.ZoneBoardTradeJournalEntry>();
        foreach (var indexName in IndexUniverse.IndexNames)
        {
            var journal = await LoadZoneBoardTradeJournalAsync(indexName, lookbackDays, pattern, ct);
            if (journal is not null)
            {
                all.AddRange(journal.Value.Trades);
            }
        }

        all = all.OrderBy(t => t.EntryTime).ToList();
        var csv = await ZoneBoardTradeJournalCsv.ToCsvAsync(all, _optionPremiums, ct);
        var fileName = $"zone-backtest-ALL-INDICES-{lookbackDays}d-{DateTime.UtcNow:yyyyMMdd}.csv";
        return File(
            new System.Text.UTF8Encoding(true).GetBytes(csv),
            "text/csv; charset=utf-8",
            fileName);
    }

    private async Task<(List<ZoneBoardPattern.ZoneBoardTradeJournalEntry> Trades, int LookbackDays, string Pattern)?> LoadZoneBoardTradeJournalAsync(
        string name,
        int lookbackDays,
        string pattern,
        CancellationToken ct)
    {
        var board = _market.Snapshot();
        if (board.Symbols.All(x => !x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }

        lookbackDays = Math.Clamp(lookbackDays, 7, 365);
        var chart = await _market.ChartForBacktestAsync(name, ZoneBoardPattern.ChartInterval, lookbackDays, ct);
        if (chart is null)
        {
            return null;
        }

        var patternNorm = string.IsNullOrWhiteSpace(pattern) ? "all" : pattern.Trim();
        var candles = chart.Candles;
        var includeB1 = patternNorm.Equals("all", StringComparison.OrdinalIgnoreCase)
            || patternNorm.Equals("b1BreakLong", StringComparison.OrdinalIgnoreCase)
            || patternNorm.Equals(ZoneBoardPattern.B1BreakLong, StringComparison.OrdinalIgnoreCase);
        var includeS1 = patternNorm.Equals("all", StringComparison.OrdinalIgnoreCase)
            || patternNorm.Equals("s1BreakShort", StringComparison.OrdinalIgnoreCase)
            || patternNorm.Equals(ZoneBoardPattern.S1BreakShort, StringComparison.OrdinalIgnoreCase);

        var trades = new List<ZoneBoardPattern.ZoneBoardTradeJournalEntry>();
        if (includeB1)
        {
            trades.AddRange(ZoneBoardPattern.JournalB1BreakLong(name, candles));
        }

        if (includeS1)
        {
            trades.AddRange(ZoneBoardPattern.JournalS1BreakShort(name, candles));
        }

        trades = trades.OrderBy(t => t.EntryTime).ToList();
        return (trades, lookbackDays, patternNorm);
    }

    /// <summary>Per-symbol gap-up / gap-down clue study (prior zone context + continuation backtest).</summary>
    [HttpGet("backtest/gap-study/{name}")]
    public async Task<IActionResult> GapStudySymbol(string name, [FromQuery] int lookbackDays = 90, CancellationToken ct = default)
    {
        lookbackDays = Math.Clamp(lookbackDays, 21, 365);
        await _market.EnsureSymbolAsync(name, ct);
        var chart = await _market.ChartForBacktestAsync(name, ZoneBoardPattern.ChartInterval, lookbackDays, ct);
        if (chart is null || chart.Candles.Count == 0)
        {
            return NotFound(new { message = "Chart data unavailable for gap study." });
        }

        var result = GapDayStudy.Analyze(name, chart.Candles);
        return Ok(new
        {
            lookbackDays,
            candleCount = chart.Candles.Count,
            result,
            clueDefinitions = GapStudyReportBuilder.ClueDefinitions(),
        });
    }

    /// <summary>Runs gap study across Nifty 50 equities (broker history required).</summary>
    [HttpGet("backtest/gap-study")]
    public async Task<IActionResult> GapStudyUniverse(
        [FromQuery] int lookbackDays = 90,
        [FromQuery] string universe = "nifty50",
        CancellationToken ct = default)
    {
        lookbackDays = Math.Clamp(lookbackDays, 21, 120);
        var symbols = ResolveGapUniverse(universe);
        var results = new List<GapStudySymbolResult>();

        foreach (var sym in symbols)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await _market.EnsureSymbolAsync(sym, ct);
                var chart = await _market.ChartForBacktestAsync(sym, ZoneBoardPattern.ChartInterval, lookbackDays, ct);
                if (chart is null || chart.Candles.Count < 100)
                {
                    continue;
                }

                results.Add(GapDayStudy.Analyze(sym, chart.Candles));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Skip illiquid / missing history names in universe sweep.
            }
        }

        var report = GapDayStudy.Aggregate(universe, results);
        return Ok(new
        {
            lookbackDays,
            report,
            symbolsAnalyzed = results.Select(r => r.Symbol).ToList(),
        });
    }

    private static IReadOnlyList<string> ResolveGapUniverse(string universe)
    {
        var key = (universe ?? "nifty50").Trim().ToLowerInvariant();
        return key switch
        {
            "banknifty" or "banknifty_stocks" => IndexUniverse.BankNifty.Where(n => !IndexUniverse.IsIndex(n)).ToArray(),
            "finnifty" or "finnifty_stocks" => IndexUniverse.FinNifty.Where(n => !IndexUniverse.IsIndex(n)).ToArray(),
            "sensex30" or "sensex" => IndexUniverse.Sensex,
            "all_equity" or "all_equity_union" => IndexUniverse.Equities,
            _ => IndexUniverse.Nifty50,
        };
    }
}
