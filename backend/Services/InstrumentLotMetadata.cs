using Microsoft.Extensions.Configuration;

namespace TradeWithBeast.Services;

/// <summary>
/// Exchange lot sizes for index and equity F&amp;O underlyings. Loaded from configuration (not hardcoded in UI).
/// </summary>
public static class InstrumentLotMetadata
{
    private static IReadOnlyDictionary<string, int> _indexLots =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    private static IReadOnlyDictionary<string, int> _equityFnoLots =
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

    public static void Configure(IConfiguration configuration)
    {
        if (_configuredLotsPinned)
        {
            return;
        }

        var section = configuration.GetSection("InstrumentLots");
        _indexLots = ReadLotMap(section.GetSection("Index"));
        _equityFnoLots = ReadLotMap(section.GetSection("EquityFno"));

        if (_indexLots.Count == 0)
        {
            _indexLots = DefaultIndexLots();
        }
    }

    private static Func<string, DateOnly?, int?>? _exchangeLots;

    /// <summary>Exchange instrument master lots win over configured fallbacks once loaded.</summary>
    public static void UseExchangeLots(Func<string, DateOnly?, int?>? lookup)
    {
        if (!_configuredLotsPinned)
        {
            _exchangeLots = lookup;
        }
    }

    private static bool _configuredLotsPinned;

    /// <summary>Tests share this static across in-process hosts; keep them on deterministic configured lots.</summary>
    internal static void PinConfiguredLots()
    {
        _configuredLotsPinned = true;
        _exchangeLots = null;
    }

    public static int LotSize(string underlying) => LotSize(underlying, expiry: null);

    public static int LotSize(string underlying, DateOnly? expiry)
    {
        if (string.IsNullOrWhiteSpace(underlying))
        {
            return 1;
        }

        var key = underlying.Trim();
        if (_exchangeLots?.Invoke(key, expiry) is int exchangeLot && exchangeLot > 0)
        {
            return exchangeLot;
        }

        if (_indexLots.TryGetValue(key, out var indexLot))
        {
            return indexLot;
        }

        if (_equityFnoLots.TryGetValue(key, out var equityLot))
        {
            return equityLot;
        }

        return 1;
    }

    /// <summary>True when the exchange (or config fallback) lists F&amp;O contracts for this underlying.</summary>
    public static bool HasFnoContracts(string underlying, DateOnly? expiry = null)
    {
        if (string.IsNullOrWhiteSpace(underlying))
        {
            return false;
        }

        var key = underlying.Trim();
        return _exchangeLots?.Invoke(key, expiry) is > 0
            || _indexLots.ContainsKey(key)
            || _equityFnoLots.ContainsKey(key);
    }

    public static bool IsIndexUnderlying(string underlying)
    {
        if (string.IsNullOrWhiteSpace(underlying))
        {
            return false;
        }

        return _indexLots.ContainsKey(underlying.Trim());
    }

    private static Dictionary<string, int> ReadLotMap(IConfigurationSection section)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var child in section.GetChildren())
        {
            if (int.TryParse(child.Value, out var lot) && lot > 0)
            {
                map[child.Key] = lot;
            }
        }

        return map;
    }

    private static IReadOnlyDictionary<string, int> DefaultIndexLots() =>
        new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["NIFTY"] = 65,
            ["MIDCPNIFTY"] = 120,
            ["BANKNIFTY"] = 30,
            ["FINNIFTY"] = 60,
            ["SENSEX"] = 20,
        };
}
