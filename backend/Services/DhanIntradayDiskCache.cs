using System.Text.Json;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Services;

/// <summary>Persist Dhan index intraday OHLC so 19 Nov (and prior sessions) survive rate limits and restarts.</summary>
public static class DhanIntradayDiskCache
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private static string CachePath =>
        Path.Combine(AppContext.BaseDirectory, "Data", "dhan-intraday-cache.json");

    public static void MergeSave(string name, string interval, IReadOnlyList<DayCandle> candles)
    {
        if (candles.Count < 8)
        {
            return;
        }

        try
        {
            var dir = Path.GetDirectoryName(CachePath);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var store = TryReadStore() ?? new Dictionary<string, CacheEntry>(StringComparer.OrdinalIgnoreCase);
            var key = $"{name.Trim().ToUpperInvariant()}|{interval}";
            var map = store.TryGetValue(key, out var existing)
                ? existing.Bars.ToDictionary(b => b.TimeUnix, b => b)
                : new Dictionary<long, DiskBar>();

            foreach (var c in candles)
            {
                var unix = c.Time.ToUnixTimeSeconds();
                map[unix] = new DiskBar(unix, c.Open, c.High, c.Low, c.Close);
            }

            var bars = map.Values.OrderBy(b => b.TimeUnix).ToList();
            store[key] = new CacheEntry(DateTimeOffset.UtcNow, bars);
            File.WriteAllText(CachePath, JsonSerializer.Serialize(store, JsonOptions));
        }
        catch
        {
            // non-fatal
        }
    }

    public static List<DayCandle> TryLoad(
        string name,
        string interval,
        DateTimeOffset? fromIst = null,
        DateTimeOffset? toIst = null)
    {
        try
        {
            var store = TryReadStore();
            if (store is null)
            {
                return [];
            }

            var key = $"{name.Trim().ToUpperInvariant()}|{interval}";
            if (!store.TryGetValue(key, out var entry))
            {
                return [];
            }

            if (DateTimeOffset.UtcNow - entry.SavedAt > TimeSpan.FromDays(8) || entry.Bars.Count < 8)
            {
                return [];
            }

            var fromUnix = fromIst?.ToUnixTimeSeconds() ?? long.MinValue;
            var toUnix = toIst?.ToUnixTimeSeconds() ?? long.MaxValue;
            return entry.Bars
                .Where(b => b.TimeUnix >= fromUnix && b.TimeUnix <= toUnix)
                .Select(b => new DayCandle(
                    DateTimeOffset.FromUnixTimeSeconds(b.TimeUnix),
                    b.Open,
                    b.High,
                    b.Low,
                    b.Close))
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    private static Dictionary<string, CacheEntry>? TryReadStore()
    {
        if (!File.Exists(CachePath))
        {
            return null;
        }

        var json = File.ReadAllText(CachePath);
        return JsonSerializer.Deserialize<Dictionary<string, CacheEntry>>(json);
    }

    private sealed record DiskBar(long TimeUnix, decimal Open, decimal High, decimal Low, decimal Close);

    private sealed record CacheEntry(DateTimeOffset SavedAt, List<DiskBar> Bars);
}