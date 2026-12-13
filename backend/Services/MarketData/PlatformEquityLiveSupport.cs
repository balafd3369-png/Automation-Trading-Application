using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services.MarketData;

/// <summary>Phase 1D.1 — live Platform worker symbol set + m.Stock WS subscribe tokens.</summary>
public static class PlatformEquityLiveSupport
{
    public const int DefaultSubscribeBatchSize = 50;

    private static readonly int[] PlatformIndexInstrumentTokens = [26000, 26009, 26037, 26074];

    public static IReadOnlyList<string> GetLiveEquitySymbols(ChartOptions options)
    {
        if (!options.PlatformEquityLiveEnabled)
        {
            return [];
        }

        var max = Math.Max(0, options.PlatformEquityLiveMaxSymbols);
        if (max == 0)
        {
            return [];
        }

        // Stages 1–2: Phase 1B pilot canaries (RELIANCE, TCS, INFY at max=3) — not alphabetical slice.
        if (max <= IndexUniverse.Phase1bPilotSymbols.Length)
        {
            return IndexUniverse.Phase1bPilotSymbols.Take(max).ToList();
        }

        return IndexUniverse.Equities.Take(max).ToList();
    }

    public static bool IsLivePlatformSymbol(string symbol, ChartOptions options)
    {
        if (string.IsNullOrWhiteSpace(symbol))
        {
            return false;
        }

        if (PlatformCandlePipeline.PlatformSymbols.Contains(symbol, StringComparer.OrdinalIgnoreCase))
        {
            return true;
        }

        // MCX commodities (NATURALGAS etc.) — enabled independently of equity flag
        if (CommodityUniverse.IsCommodity(symbol) && options.PlatformCommodityLiveEnabled)
        {
            return true;
        }

        if (!options.PlatformEquityLiveEnabled)
        {
            return false;
        }

        return GetLiveEquitySymbols(options).Contains(symbol, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Register MCX commodity tokens from options into <see cref="CommodityUniverse"/> and <see cref="IndexUniverse"/>.</summary>
    public static void RegisterCommodityTokens(ChartOptions options)
    {
        if (!options.PlatformCommodityLiveEnabled)
        {
            return;
        }

        if (options.McxNaturalGasToken > 0)
        {
            CommodityUniverse.RegisterToken("NATURALGAS", options.McxNaturalGasToken);
        }
    }

    public static IReadOnlyList<int> BuildWorkerInstrumentTokens(ChartOptions options)
    {
        IndexUniverse.RegisterKnownEquityInstrumentTokens();
        RegisterCommodityTokens(options);

        var set = new HashSet<int>(PlatformIndexInstrumentTokens);

        // MCX commodity tokens
        if (options.PlatformCommodityLiveEnabled)
        {
            foreach (var token in CommodityUniverse.AllRegisteredTokens())
            {
                if (token > 0)
                {
                    set.Add(token);
                }
            }
        }

        foreach (var equity in GetLiveEquitySymbols(options))
        {
            if (IndexUniverse.TryGetEquityInstrumentToken(equity, out var token) && token > 0)
            {
                set.Add(token);
            }
        }

        foreach (var (name, token) in IndexUniverse.EquityInstrumentTokenSnapshot())
        {
            if (token <= 0 || !IsLivePlatformSymbol(name, options))
            {
                continue;
            }

            set.Add(token);
        }

        return set.OrderBy(t => t).ToList();
    }

    public static IReadOnlyList<IReadOnlyList<int>> BatchSubscribeTokens(
        IReadOnlyList<int> tokens,
        int batchSize = DefaultSubscribeBatchSize)
    {
        if (tokens.Count == 0)
        {
            return [];
        }

        var size = Math.Max(1, batchSize);
        var batches = new List<IReadOnlyList<int>>();
        for (var i = 0; i < tokens.Count; i += size)
        {
            batches.Add(tokens.Skip(i).Take(size).ToList());
        }

        return batches;
    }

    public static int CountLiveEquitiesMissingTokens(ChartOptions options)
    {
        if (!options.PlatformEquityLiveEnabled)
        {
            return 0;
        }

        var missing = 0;
        foreach (var equity in GetLiveEquitySymbols(options))
        {
            if (!IndexUniverse.TryGetEquityInstrumentToken(equity, out var token) || token <= 0)
            {
                missing++;
            }
        }

        return missing;
    }
}