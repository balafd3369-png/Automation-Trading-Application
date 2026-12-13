namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// MCX commodity symbol registry.
/// Instrument tokens are configurable via <see cref="TradeWithBeast.Configuration.ChartOptions"/>
/// and must be updated when the front-month contract rolls over.
/// </summary>
public static class CommodityUniverse
{
    public const string Exchange = "MCX";

    /// <summary>All known MCX commodity board names.</summary>
    public static readonly string[] CommodityNames = ["NATURALGAS"];

    private static readonly object Gate = new();
    private static readonly Dictionary<string, int> TokensBySymbol = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> SymbolsByToken = new();

    public static bool IsCommodity(string? symbol) =>
        !string.IsNullOrWhiteSpace(symbol) &&
        CommodityNames.Contains(symbol.Trim().ToUpperInvariant(), StringComparer.OrdinalIgnoreCase);

    /// <summary>Register an MCX instrument token for <paramref name="symbol"/>; silently skips token &lt;= 0.</summary>
    public static void RegisterToken(string symbol, int token)
    {
        if (token <= 0 || string.IsNullOrWhiteSpace(symbol))
        {
            return;
        }

        var key = symbol.Trim().ToUpperInvariant();
        lock (Gate)
        {
            // If a different token was previously registered, remove the old mapping.
            if (TokensBySymbol.TryGetValue(key, out var old) && old != token)
            {
                SymbolsByToken.Remove(old);
            }

            TokensBySymbol[key] = token;
            SymbolsByToken[token] = key;
        }
    }

    public static bool TryGetToken(string symbol, out int token)
    {
        lock (Gate)
        {
            return TokensBySymbol.TryGetValue(symbol.Trim().ToUpperInvariant(), out token);
        }
    }

    public static bool TryResolveBoardByToken(int token, out string boardName)
    {
        if (token <= 0)
        {
            boardName = "";
            return false;
        }

        lock (Gate)
        {
            return SymbolsByToken.TryGetValue(token, out boardName!);
        }
    }

    public static IReadOnlyList<int> AllRegisteredTokens()
    {
        lock (Gate)
        {
            return SymbolsByToken.Keys.ToList();
        }
    }
}
