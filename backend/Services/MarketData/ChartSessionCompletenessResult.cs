namespace TradeWithBeast.Services.MarketData;

public sealed record ChartSessionCompletenessResult(
    string Symbol,
    string Interval,
    DateOnly SessionDateIst,
    int ExpectedBars,
    int ActualBars,
    decimal CompletenessPercent,
    ChartCompletenessVerdict Verdict,
    string Detail);