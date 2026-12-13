using TradeWithBeast.Models;
using TradeWithBeast.Services;
using Xunit;

namespace TradeWithBeast.Tests.Services;

public sealed class ZoneBoardIntradayStrategyTests
{
    private static DateOnly IstToday()
    {
        var ist = IndiaStandardTime.Zone;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist).DateTime);
    }

    [Fact]
    public void B1_break_skipped_when_board_breadth_fails()
    {
        var sessions = new ZoneBoardSessionTracker();
        var day = IstToday();
        const decimal b1 = 25000m;
        const decimal s1 = 24900m;
        const decimal s2 = 24800m;
        sessions.Update("NIFTY", 24990m, b1, s1, s2, day);
        sessions.Update("NIFTY", 25010m, b1, s1, s2, day);

        var index = IndexContext("NIFTY", 25010m, b1);
        var options = NiftyOptionLegs(25010m);
        var strategy = new ZoneBoardIntradayStrategy(sessions, new FixedBoardCounts(2, 1, 20));

        var candidates = strategy.Generate(
            [index, .. options],
            new Dictionary<string, decimal> { ["NIFTY"] = 24990m }).ToList();

        Assert.Empty(candidates);
    }

    [Fact]
    public void B1_break_emits_when_breadth_ok_and_index_crosses()
    {
        var sessions = new ZoneBoardSessionTracker();
        var day = IstToday();
        const decimal b1 = 25000m;
        const decimal s1 = 24900m;
        const decimal s2 = 24800m;
        sessions.Update("NIFTY", 24990m, b1, s1, s2, day);
        sessions.Update("NIFTY", 25010m, b1, s1, s2, day);

        var index = IndexContext("NIFTY", 25010m, b1);
        var options = NiftyOptionLegs(25010m);
        var strategy = new ZoneBoardIntradayStrategy(sessions, new FixedBoardCounts(8, 4, 10));

        var candidate = Assert.Single(strategy.Generate(
            [index, .. options],
            new Dictionary<string, decimal> { ["NIFTY"] = 24990m }));

        Assert.Equal(ZoneBoardPattern.B1BreakLong, candidate.Strategy);
        Assert.Contains(candidate.Evidence, e => e.StartsWith("breadth:", StringComparison.Ordinal));
        Assert.Contains(candidate.Evidence, e => e.Contains("auto-admit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Nifty_B1_rollout_allows_paper_auto()
    {
        Assert.Equal(ZoneStrategyRollout.PhasePaperAuto, ZoneStrategyRollout.GetPhase(ZoneBoardPattern.B1BreakLong, "NIFTY"));
        Assert.True(ZoneStrategyRollout.AllowPaperAutoExecute(ZoneBoardPattern.B1BreakLong, "NIFTY"));
    }

    private static MarketContextSnapshot IndexContext(string symbol, decimal last, decimal b1) =>
        new(
            symbol,
            "INDEX",
            last,
            Quote(last),
            new(null, null, 1m, 10m, "UP", "ABOVE_B1", "TRENDING",
            [
                "todayOpen=24950",
                $"B2={b1 + 200m:0.##}",
                $"B1={b1:0.##}",
                "S=24950",
                $"S1={b1 - 100m:0.##}",
                $"S2={b1 - 200m:0.##}",
            ]));

    private static IReadOnlyList<MarketContextSnapshot> NiftyOptionLegs(decimal spot)
    {
        var at = DateTimeOffset.UtcNow;
        var plan = ZoneBoardOptionEstimator.PlanStrikes("NIFTY", "BULLISH", spot, at);
        var expiry = new DateTimeOffset(plan.ExpiryDate.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(5.5));
        var ymd = plan.ExpiryDate.ToString("yyyyMMdd", System.Globalization.CultureInfo.InvariantCulture);
        return
        [
            Option($"NIFTY {ymd} {(int)plan.ItmStrike} CE", 200m, plan.ItmStrike, expiry, "CE"),
            Option($"NIFTY {ymd} {(int)plan.OtmStrike} CE", 170m, plan.OtmStrike, expiry, "CE"),
            Option($"NIFTY {ymd} {(int)plan.AtmStrike} PE", 180m, plan.AtmStrike, expiry, "PE"),
            Option($"NIFTY {ymd} {(int)(plan.AtmStrike - plan.Step)} PE", 150m, plan.AtmStrike - plan.Step, expiry, "PE"),
        ];
    }

    private static MarketContextSnapshot Option(
        string symbol,
        decimal last,
        decimal strike,
        DateTimeOffset expiry,
        string right) =>
        new(symbol, "OPTION", last, Quote(last), new(null, null, 1m, null, "UP", "OPTION_PREMIUM", "DERIVATIVE",
            [$"strike={strike}", $"right={right}", $"expiry={expiry:O}", "underlying=NIFTY"]));

    private static QuoteMetadata Quote(decimal last) =>
        new("test", "NFO", null, DateTimeOffset.UtcNow, 0, true, last - 1m, last + 1m, 1000, 5000, []);

    private sealed class FixedBoardCounts(int buying, int selling, int range) : IMarketBoardSnapshot
    {
        public BoardCounts GetBoardCounts() => new(buying, selling, range);
    }
}
