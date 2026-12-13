namespace TradeWithBeast.Broker;

public sealed record DhanWebSocketTick(
    int SecurityId,
    byte ExchangeSegment,
    decimal Last,
    decimal DayOpen,
    decimal DayHigh,
    decimal DayLow,
    DateTimeOffset? ExchangeTimestamp);