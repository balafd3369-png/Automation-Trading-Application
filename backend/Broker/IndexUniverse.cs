namespace TradeWithBeast.Broker;

public static class IndexUniverse
{
    public static readonly string[] IndexNames = ["NIFTY", "SENSEX", "BANKNIFTY", "FINNIFTY", "MIDCPNIFTY"];

    /// <summary>Phase 1B pilot — Nifty 50 subset (historical Platform onboarding).</summary>
    public static readonly string[] Phase1bPilotSymbols =
    [
        "RELIANCE", "TCS", "INFY", "HDFCBANK", "ICICIBANK", "SBIN", "ITC", "LT", "BHARTIARTL", "KOTAKBANK",
    ];

    public static readonly string[] Nifty50 =
    [
        "ADANIENT", "ADANIPORTS", "APOLLOHOSP", "ASIANPAINT", "AXISBANK",
        "BAJAJ-AUTO", "BAJFINANCE", "BAJAJFINSV", "BEL", "BHARTIARTL",
        "BPCL", "CIPLA", "COALINDIA", "DRREDDY", "EICHERMOT",
        "GRASIM", "HCLTECH", "HDFCBANK", "HDFCLIFE", "HEROMOTOCO",
        "HINDALCO", "HINDUNILVR", "ICICIBANK", "INDUSINDBK", "INFY",
        "ITC", "JIOFIN", "JSWSTEEL", "KOTAKBANK", "LT",
        "M&M", "MARUTI", "NESTLEIND", "NTPC", "ONGC",
        "POWERGRID", "RELIANCE", "SBILIFE", "SBIN", "SHRIRAMFIN",
        "SUNPHARMA", "TATACONSUM", "TATAMOTORS", "TATASTEEL", "TCS",
        "TECHM", "TITAN", "TRENT", "ULTRACEMCO", "WIPRO",
    ];

    public static readonly string[] Sensex =
    [
        "ASIANPAINT", "AXISBANK", "BAJAJ-AUTO", "BAJFINANCE", "BHARTIARTL",
        "HCLTECH", "HDFCBANK", "HINDUNILVR", "ICICIBANK", "INDUSINDBK",
        "INFY", "ITC", "JSWSTEEL", "KOTAKBANK", "LT",
        "M&M", "MARUTI", "NESTLEIND", "NTPC", "POWERGRID",
        "RELIANCE", "SBIN", "SUNPHARMA", "TATAMOTORS", "TATASTEEL",
        "TCS", "TECHM", "TITAN", "ULTRACEMCO", "WIPRO",
    ];

    public static readonly string[] BankNifty =
    [
        "AUBANK", "AXISBANK", "BANKBARODA", "CANBK", "FEDERALBNK",
        "HDFCBANK", "ICICIBANK", "IDFCFIRSTB", "INDUSINDBK", "KOTAKBANK",
        "PNB", "SBIN",
    ];

    public static readonly string[] FinNifty =
    [
        "AXISBANK", "BAJFINANCE", "BAJAJFINSV", "BANKBARODA", "CANBK",
        "CHOLAFIN", "FEDERALBNK", "HDFCAMC", "HDFCBANK", "HDFCLIFE",
        "ICICIBANK", "ICICIGI", "ICICIPRULI", "IDFCFIRSTB", "INDUSINDBK",
        "KOTAKBANK", "LICHSGFIN", "MUTHOOTFIN", "PFC", "PNB",
        "RECLTD", "SBICARD", "SBILIFE", "SBIN", "SHRIRAMFIN",
    ];

    public static IReadOnlyList<string> Equities { get; } =
        Nifty50.Concat(Sensex).Concat(BankNifty).Concat(FinNifty)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    public static IReadOnlyList<string> AllNames { get; } =
        IndexNames.Concat(Equities).ToArray();

    /// <summary>
    /// Board symbol → m.Stock quote instrument keys when the NSE ticker no longer matches the index name.
    /// Must be declared before <see cref="QuoteKeys"/> (static init order).
    /// </summary>
    private static readonly Dictionary<string, string[]> EquityQuoteAliasOverrides =
        new(StringComparer.OrdinalIgnoreCase)
        {
            // Post-demerger: Nifty still uses TATAMOTORS; live NSE symbols are TMCV / TMPV.
            ["TATAMOTORS"] = ["NSE:TMCV-EQ", "NSE:TMPV-EQ", "NSE:TATAMOTORS-EQ"],
            // NSE EQ ticker is ICICILIFE; board name stays ICICIPRULI.
            ["ICICIPRULI"] =
                ["NSE:ICICIPRULI-EQ", "NSE:ICICIPRULI", "NSE:ICICILIFE-EQ", "NSE:ICICILIFE"],
        };

    /// <summary>Board symbol → NSE trading symbol when they differ (Dhan / m.Stock scrip keys).</summary>
    private static readonly Dictionary<string, string> EquityTradingSymbolOverrides =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["ICICIPRULI"] = "ICICILIFE",
        };

    public static Dictionary<string, string[]> QuoteKeys { get; } = BuildQuoteKeys();

    private static readonly object QuoteKeyGate = new();
    private static readonly object EquityTokenGate = new();
    private static readonly Dictionary<string, int> EquityInstrumentTokensBySymbol = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<int, string> EquityInstrumentTokensByToken = new();

    public static bool IsIndex(string name) =>
        IndexNames.Contains(name, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// NIFTY expires weekly on Tuesday and SENSEX weekly on Thursday; BANKNIFTY, FINNIFTY and MIDCPNIFTY
    /// only have the month's last Tuesday. m.Stock resolves a non-existent weekly date to the monthly
    /// contract, so a wrong date silently prices a different contract. Must match the frontend's expiries().
    /// </summary>
    public static DateTime NextOptionExpiryOnOrAfter(string underlying, DateTime date)
    {
        var name = underlying.ToUpperInvariant();
        var weekday = OptionExpiryWeekday(name);
        // Only NIFTY and SENSEX list weekly contracts; stock options and the other indices expire monthly.
        var monthlyOnly = name is not ("NIFTY" or "SENSEX");
        var from = date.Date;
        var nominal = from;
        for (var guard = 0; guard < 400; guard++, nominal = nominal.AddDays(1))
        {
            if (nominal.DayOfWeek != weekday || (monthlyOnly && nominal.AddDays(7).Month == nominal.Month))
            {
                continue;
            }

            // Exchanges move an expiry that falls on a holiday to the previous trading day.
            var actual = nominal;
            while (!TradeWithBeast.Services.NseCashSession.IsTradingDay(actual))
            {
                actual = actual.AddDays(-1);
            }

            if (actual >= from)
            {
                return actual;
            }
        }

        return from;
    }

    /// <summary>
    /// True when <paramref name="expiry"/> is the month's last expiry (including a holiday-shifted one),
    /// i.e. the contract that trades under the monthly symbol (e.g. NIFTY26DEC…).
    /// </summary>
    public static bool IsMonthlyOptionExpiry(string underlying, DateTime expiry)
    {
        var weekday = OptionExpiryWeekday(underlying.ToUpperInvariant());
        var nominal = expiry.Date;
        while (nominal.DayOfWeek != weekday)
        {
            nominal = nominal.AddDays(1);
        }

        return nominal.AddDays(7).Month != nominal.Month;
    }

    private static DayOfWeek OptionExpiryWeekday(string name) =>
        name == "SENSEX" ? DayOfWeek.Thursday : DayOfWeek.Tuesday;

    public static string DefaultExchange(string name)
    {
        if (name.Equals("SENSEX", StringComparison.OrdinalIgnoreCase))
        {
            return "BSE";
        }

        if (TradeWithBeast.Services.MarketData.CommodityUniverse.IsCommodity(name))
        {
            return TradeWithBeast.Services.MarketData.CommodityUniverse.Exchange;
        }

        return "NSE";
    }

    public static int DefaultInstrumentToken(string name)
    {
        if (name.Equals("SENSEX", StringComparison.OrdinalIgnoreCase))
        {
            return 999901;
        }

        if (name.Equals("NIFTY", StringComparison.OrdinalIgnoreCase))
        {
            return 26000;
        }

        if (name.Equals("BANKNIFTY", StringComparison.OrdinalIgnoreCase))
        {
            return 26009;
        }

        if (name.Equals("FINNIFTY", StringComparison.OrdinalIgnoreCase))
        {
            return 26037;
        }

        if (name.Equals("MIDCPNIFTY", StringComparison.OrdinalIgnoreCase))
        {
            return 26074;
        }

        if (TryGetEquityInstrumentToken(name, out var equityToken))
        {
            return equityToken;
        }

        return 0;
    }

    public static bool TryGetEquityInstrumentToken(string symbol, out int token)
    {
        token = 0;
        var name = symbol.Trim().ToUpperInvariant();
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        lock (EquityTokenGate)
        {
            return EquityInstrumentTokensBySymbol.TryGetValue(name, out token);
        }
    }

  /// <summary>Persists m.Stock NSE EQ token for chart backfill and WS tick routing.</summary>
    public static void RegisterEquityInstrumentToken(string symbol, int token)
    {
        if (token <= 0)
        {
            return;
        }

        var name = symbol.Trim().ToUpperInvariant();
        lock (EquityTokenGate)
        {
            EquityInstrumentTokensBySymbol[name] = token;
            EquityInstrumentTokensByToken[token] = name;
        }
    }

    /// <summary>Phase 1B pilot m.Stock tokens — bootstrap zone history before live quote resolve.</summary>
    public static void RegisterPhase1bPilotInstrumentTokens()
    {
        RegisterKnownEquityInstrumentTokens();
    }

    /// <summary>Pilot + board aliases where m.Stock quote resolve fails (NSE ticker ≠ board name).</summary>
    public static void RegisterKnownEquityInstrumentTokens()
    {
        foreach (var (symbol, token) in Phase1bPilotInstrumentTokens)
        {
            RegisterEquityInstrumentToken(symbol, token);
        }

        foreach (var (symbol, token) in EquityInstrumentTokenOverrides)
        {
            RegisterEquityInstrumentToken(symbol, token);
        }
    }

    public static bool TryGetEquityTradingSymbol(string boardSymbol, out string nseTradingSymbol)
    {
        var board = boardSymbol.Trim();
        if (EquityTradingSymbolOverrides.TryGetValue(board, out var alt))
        {
            nseTradingSymbol = alt;
            return true;
        }

        nseTradingSymbol = board;
        return !string.IsNullOrEmpty(board);
    }

    private static readonly (string Symbol, int Token)[] EquityInstrumentTokenOverrides =
    [
        ("ICICIPRULI", 18652), // NSE:ICICILIFE (Dhan securityId / m.Stock NSE token)
    ];

    private static readonly (string Symbol, int Token)[] Phase1bPilotInstrumentTokens =
    [
        ("RELIANCE", 2885),
        ("TCS", 11536),
        ("INFY", 1594),
        ("HDFCBANK", 1333),
        ("ICICIBANK", 4963),
        ("SBIN", 3045),
        ("ITC", 1660),
        ("LT", 11483),
        ("BHARTIARTL", 10604),
        ("KOTAKBANK", 1922),
    ];

    public static IReadOnlyDictionary<string, int> EquityInstrumentTokenSnapshot()
    {
        lock (EquityTokenGate)
        {
            return new Dictionary<string, int>(EquityInstrumentTokensBySymbol, StringComparer.OrdinalIgnoreCase);
        }
    }

  /// <summary>Exchanges to try for intraday chart history (SENSEX is BSE-only).</summary>
    public static IReadOnlyList<string> ChartExchanges(string name, string? symbolExchange)
    {
        if (name.Equals("SENSEX", StringComparison.OrdinalIgnoreCase))
        {
            return ["BSE"];
        }

        var list = new List<string>();
        if (!string.IsNullOrWhiteSpace(symbolExchange))
        {
            list.Add(symbolExchange.Trim());
        }

        if (!list.Contains("NSE", StringComparer.OrdinalIgnoreCase))
        {
            list.Add("NSE");
        }

        return list;
    }

    /// <summary>Instrument tokens to try for chart history (live broker token first).</summary>
    public static IReadOnlyList<int> ChartInstrumentTokens(string name, int liveToken)
    {
        if (name.Equals("SENSEX", StringComparison.OrdinalIgnoreCase))
        {
            var tokens = new List<int>();
            if (liveToken > 0)
            {
                tokens.Add(liveToken);
            }

            foreach (var candidate in new[] { 999901, 1 })
            {
                if (!tokens.Contains(candidate))
                {
                    tokens.Add(candidate);
                }
            }

            return tokens;
        }

        var primary = liveToken > 0 ? liveToken : DefaultInstrumentToken(name);
        return primary > 0 ? [primary] : [];
    }

    /// <summary>Maps m.Stock quote payload keys (e.g. NSE:ICICIPRULI-EQ) to board symbols.</summary>
    public static bool TryResolveBoardFromInstrumentKey(string instrumentKey, out string boardName)
    {
        foreach (var kv in QuoteKeys)
        {
            if (kv.Value.Any(alias => alias.Equals(instrumentKey, StringComparison.OrdinalIgnoreCase)))
            {
                boardName = kv.Key;
                return true;
            }
        }

        var colon = instrumentKey.IndexOf(':');
        if (colon >= 0 && colon < instrumentKey.Length - 1)
        {
            var ticker = instrumentKey[(colon + 1)..].Trim();
            if (ticker.EndsWith("-EQ", StringComparison.OrdinalIgnoreCase))
            {
                ticker = ticker[..^3];
            }

            if (QuoteKeys.ContainsKey(ticker))
            {
                boardName = ticker;
                return true;
            }
        }

        boardName = "";
        return false;
    }

    /// <summary>Registers NSE/BSE quote aliases for equities not in the default board universe.</summary>
    public static bool TryRegisterEquity(string symbol, out string[] quoteKeys)
    {
        var name = symbol.Trim().ToUpperInvariant();
        if (IsIndex(name))
        {
            quoteKeys = QuoteKeys[name];
            return true;
        }

        lock (QuoteKeyGate)
        {
            if (QuoteKeys.TryGetValue(name, out quoteKeys!))
            {
                return true;
            }

            quoteKeys = [$"NSE:{name}-EQ", $"BSE:{name}"];
            QuoteKeys[name] = quoteKeys;
            return true;
        }
    }

    /// <summary>m.Stock / NSE-BSE instrument tokens mapped to board symbols.</summary>
    public static bool TryResolveBoardByInstrumentToken(int instrumentToken, string? exchange, out string boardName)
    {
        var ex = (exchange ?? "NSE").Trim().ToUpperInvariant();
        if (ex is "NSE" or "NFO")
        {
            lock (EquityTokenGate)
            {
                if (EquityInstrumentTokensByToken.TryGetValue(instrumentToken, out boardName!))
                {
                    return true;
                }
            }

            if (NseInstrumentTokens.TryGetValue(instrumentToken, out boardName!))
            {
                return true;
            }
        }

        if (ex is "BSE" or "BFO" && BseInstrumentTokens.TryGetValue(instrumentToken, out boardName!))
        {
            return true;
        }

        // MCX commodities (NATURALGAS, etc.)
        if (TradeWithBeast.Services.MarketData.CommodityUniverse.TryResolveBoardByToken(instrumentToken, out boardName!))
        {
            return true;
        }

        boardName = "";
        return false;
    }

    private static readonly Dictionary<int, string> NseInstrumentTokens = new()
    {
        [26000] = "NIFTY",
        [26009] = "BANKNIFTY",
        [26037] = "FINNIFTY",
        [26074] = "MIDCPNIFTY",
    };

    private static readonly Dictionary<int, string> BseInstrumentTokens = new()
    {
        [1] = "SENSEX",
        [999901] = "SENSEX",
    };

    public static IEnumerable<int> AllKnownIndexInstrumentTokens() =>
        NseInstrumentTokens.Keys.Concat(BseInstrumentTokens.Keys).Distinct();

    private static Dictionary<string, string[]> BuildQuoteKeys()
    {
        var map = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["NIFTY"] = ["NSE:NIFTY 50"],
            ["SENSEX"] = ["BSE:SENSEX", "BSE:SENSEX 50"],
            ["BANKNIFTY"] = ["NSE:NIFTY BANK", "NSE:NIFTY BANK INDEX"],
            ["FINNIFTY"] = ["NSE:NIFTY FIN SERVICE", "NSE:FINNIFTY"],
            ["MIDCPNIFTY"] = ["NSE:NIFTY MID SELECT", "NSE:MIDCPNIFTY"],
        };

        foreach (var equity in Equities)
        {
            map[equity] = EquityQuoteAliasOverrides.TryGetValue(equity, out var aliases)
                ? aliases
                : [$"NSE:{equity}-EQ"];
        }

        return map;
    }
}
