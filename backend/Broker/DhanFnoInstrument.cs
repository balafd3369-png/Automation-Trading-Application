namespace TradeWithBeast.Broker;

/// <summary>NSE/BSE F&amp;O row from Dhan scrip master.</summary>
public readonly record struct DhanFnoInstrument(
    int SecurityId,
    string ExchangeSegment,
    string Instrument,
    string TradingSymbol);