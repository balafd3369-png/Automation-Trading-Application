using TradeWithBeast.Configuration;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

public sealed record LiveExecutionRiskValidationResult(
    bool Allowed,
    bool DailyOrderLimitExceeded,
    StructuredRiskDecision Decision,
    RiskAssessment? Assessment);

public sealed class LiveExecutionRiskValidator
{
    private static readonly TimeZoneInfo Ist = IndiaStandardTime.Zone;

    private readonly PortfolioRiskManager _risk;
    private readonly TradeHistoryStore _history;
    private readonly TradingLimitsOptions _limits;

    public LiveExecutionRiskValidator(
        PortfolioRiskManager risk,
        TradeHistoryStore history,
        TradingLimitsOptions limits)
    {
        _risk = risk;
        _history = history;
        _limits = limits;
    }

    public LiveExecutionRiskValidationResult Validate(
        PaperTradeProposal proposal,
        PaperAgentSnapshot paper,
        bool treatMarketAsOpen,
        string correlationId)
    {
        var config = paper.Config
            ?? new PaperAgentConfig(100_000m, 10_000m, 5_000m, 30);
        var istNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist);
        var istDay = DateOnly.FromDateTime(istNow.DateTime);

        if (_limits.MaxOrdersPerDay > 0)
        {
            var submittedToday = _history.CountLiveSubmissionsOnIstDay(istDay);
            if (submittedToday >= _limits.MaxOrdersPerDay)
            {
                var limitDecision = BuildDecision(
                    correlationId,
                    proposal.Strategy,
                    FormatDailyLoss(paper.RealizedPnl, config.MaxDailyLoss),
                    $"{paper.Positions.Count}/{config.MaxOpenPositions}",
                    "limit check",
                    "Rejected",
                    $"Daily live order limit reached ({submittedToday}/{_limits.MaxOrdersPerDay}).");
                return new(false, true, limitDecision, null);
            }
        }

        var liveOpen = _history.ReadLiveTrades(true);
        var openPositions = paper.Positions.Count + liveOpen.Count;
        var aggregateOpenRisk = paper.Positions.Sum(p => p.MaxRisk)
            + liveOpen.Sum(t => t.Proposal.MaxRisk);
        var exposures = paper.Positions
            .Select(p => new PortfolioExposure(p.Underlying, p.Direction, p.MaxRisk, p.Strategy))
            .Concat(liveOpen.Select(t => new PortfolioExposure(
                t.Proposal.Underlying,
                t.Proposal.Direction,
                t.Proposal.MaxRisk,
                t.Proposal.Strategy)))
            .ToList();

        var assessAt = treatMarketAsOpen ? TradingSessionSampleTimeUtc() : DateTimeOffset.UtcNow;
        var candidate = LiveProposalRiskMapper.ToCandidate(proposal);
        var assessment = _risk.Assess(
            candidate,
            config,
            paper.RealizedPnl,
            aggregateOpenRisk,
            openPositions,
            exposures,
            assessAt,
            paperTrading: false,
            brokerAvailableFunds: paper.BrokerAvailableFunds);

        var rejections = assessment.Rejections.ToList();
        if (treatMarketAsOpen)
        {
            rejections.RemoveAll(reason =>
                reason.Contains("outside entry session", StringComparison.OrdinalIgnoreCase));
        }

        var proposalQty = Math.Max(1, proposal.Quantity);
        if (assessment.QuantityMultiplier < proposalQty)
        {
            rejections.Add(
                $"live position size exceeds risk budget (allowed {assessment.QuantityMultiplier}, proposed {proposalQty})");
        }

        var accepted = rejections.Count == 0 && assessment.QuantityMultiplier >= proposalQty;
        var dailyLossStatus = FormatDailyLoss(paper.RealizedPnl, config.MaxDailyLoss);
        var positionStatus = $"{openPositions}/{config.MaxOpenPositions}";
        var capitalStatus = FormatCapitalCheck(assessment, paper.BrokerAvailableFunds);
        var reason = accepted ? "Live risk checks passed." : string.Join("; ", rejections);
        var decision = BuildDecision(
            correlationId,
            proposal.Strategy,
            dailyLossStatus,
            positionStatus,
            capitalStatus,
            accepted ? "Approved" : "Rejected",
            reason);

        if (!accepted)
        {
            return new(false, false, decision, assessment);
        }

        return new(true, false, decision, assessment);
    }

    private static StructuredRiskDecision BuildDecision(
        string correlationId,
        string strategy,
        object dailyLoss,
        object positionCount,
        object capitalCheck,
        string riskDecision,
        string reason) =>
        new(
            correlationId,
            strategy,
            dailyLoss.ToString() ?? "",
            positionCount.ToString() ?? "",
            capitalCheck.ToString() ?? "",
            riskDecision,
            reason);

    private static string FormatDailyLoss(decimal realizedPnl, decimal maxDailyLoss)
    {
        if (realizedPnl <= -maxDailyLoss)
        {
            return $"FAIL realized ₹{realizedPnl:N2} vs limit ₹{maxDailyLoss:N2}";
        }

        return $"PASS realized ₹{realizedPnl:N2} vs limit ₹{maxDailyLoss:N2}";
    }

    private static string FormatCapitalCheck(RiskAssessment assessment, decimal? brokerFunds)
    {
        if (assessment.Rejections.Any(r => r.Contains("insufficient risk or capital", StringComparison.OrdinalIgnoreCase)))
        {
            return $"FAIL required ₹{assessment.CapitalRequired:N2}, broker ₹{brokerFunds:N2}";
        }

        return $"PASS required ₹{assessment.CapitalRequired:N2}, broker ₹{brokerFunds:N2}";
    }

    private static DateTimeOffset TradingSessionSampleTimeUtc()
    {
        var ist = new DateTime(2024, 6, 3, 10, 30, 0, DateTimeKind.Unspecified);
        var offset = TimeZoneInfo.ConvertTimeToUtc(ist, Ist);
        return offset;
    }
}
