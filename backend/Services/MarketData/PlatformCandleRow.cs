namespace TradeWithBeast.Services.MarketData;

public sealed record PlatformCandleRow(
    string Symbol,
    string Interval,
    DateTimeOffset BarTime,
    decimal Open,
    decimal High,
    decimal Low,
    decimal Close,
    long Volume = 0,
    string Source = "seed");