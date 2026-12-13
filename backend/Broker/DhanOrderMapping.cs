namespace TradeWithBeast.Broker;

public static class DhanOrderMapping
{
    public static string MapExchangeSegment(string exchange, bool isDerivative)
    {
        var ex = (exchange ?? "NSE").Trim().ToUpperInvariant();
        if (isDerivative)
        {
            return ex is "BSE" or "BFO" ? "BSE_FNO" : "NSE_FNO";
        }

        return ex is "BSE" ? "BSE_EQ" : "NSE_EQ";
    }

    public static string MapProductType(string product)
    {
        var p = (product ?? "MIS").Trim().ToUpperInvariant();
        return p switch
        {
            "MIS" or "INTRADAY" => "INTRADAY",
            "CNC" or "NRML" when p == "CNC" => "CNC",
            "NRML" => "MARGIN",
            _ => "INTRADAY",
        };
    }

    public static string MapOrderType(string orderType)
    {
        var t = (orderType ?? "LIMIT").Trim().ToUpperInvariant();
        return t switch
        {
            "MARKET" => "MARKET",
            "SL" or "SL-L" or "STOP_LOSS" => "STOP_LOSS",
            "SL-M" or "STOP_LOSS_MARKET" => "STOP_LOSS_MARKET",
            _ => "LIMIT",
        };
    }

    public static bool LooksLikeDerivativeSymbol(string tradingSymbol) =>
        tradingSymbol.Contains("CE", StringComparison.OrdinalIgnoreCase)
        || tradingSymbol.Contains("PE", StringComparison.OrdinalIgnoreCase)
        || tradingSymbol.Contains("FUT", StringComparison.OrdinalIgnoreCase);
}