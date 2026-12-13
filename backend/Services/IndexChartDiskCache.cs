using System.Text.Json;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>Persist last good index 5m/15m chart so restarts survive Dhan rate limits.</summary>
public static class IndexChartDiskCache
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private static string CachePath =>
        Path.Combine(AppContext.BaseDirectory, "Data", "index-chart-cache.json");

    public static void Save(string name, string interval, IReadOnlyList<ChartBar> bars)
    {
        if (bars.Count < 16)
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
            store[key] = new CacheEntry(DateTimeOffset.UtcNow, bars.ToList());
            var json = JsonSerializer.Serialize(store, JsonOptions);
            File.WriteAllText(CachePath, json);
        }
        catch
        {
            // non-fatal
        }
    }

    public static IReadOnlyList<ChartBar>? TryLoad(string name, string interval)
    {
        try
        {
            var store = TryReadStore();
            if (store is null)
            {
                return null;
            }

            var key = $"{name.Trim().ToUpperInvariant()}|{interval}";
            if (!store.TryGetValue(key, out var entry))
            {
                return null;
            }

            if (DateTimeOffset.UtcNow - entry.SavedAt > TimeSpan.FromDays(5) || entry.Bars.Count < 16)
            {
                return null;
            }

            var lastDay = NseCashSession.BarIstDate(entry.Bars[^1].Time);
            if (lastDay < NseCashSession.LastTradedSessionDate().AddDays(-10))
            {
                return null;
            }

            return entry.Bars;
        }
        catch
        {
            return null;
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

    private sealed record CacheEntry(DateTimeOffset SavedAt, List<ChartBar> Bars);
}