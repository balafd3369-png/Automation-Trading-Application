using System.Text.Json;
using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>Shipped index snapshot shaped like NIFTY — scaled per symbol when Dhan history is empty.</summary>
public static class IndexBundledChartSeed
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    private sealed class BundleDto
    {
        public string Name { get; set; } = "";
        public List<ChartBar> Candles { get; set; } = [];
    }

    public static List<ChartBar> TryLoad(string name, string interval, decimal anchor)
    {
        if (!IndexUniverse.IsIndex(name) || interval == "day" || anchor <= 0)
        {
            return [];
        }

        var template = LoadNiftyTemplate(interval);
        if (template.Count < 8)
        {
            return [];
        }

        return ChartBarSanitizer.ScaleAllBarsToAnchor(template, anchor);
    }

    private static List<ChartBar> LoadNiftyTemplate(string interval)
    {
        foreach (var path in ResolvePaths("_chart-nifty.json"))
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var json = File.ReadAllText(path);
                var dto = JsonSerializer.Deserialize<BundleDto>(json, JsonOptions);
                if (dto?.Candles is not { Count: >= 8 })
                {
                    continue;
                }

                var bars = dto.Candles
                    .Where(c => c.Open > 0 && c.High >= c.Low && c.Close > 0)
                    .OrderBy(c => c.Time)
                    .ToList();
                bars = ChartSessionMerger.FilterIntradayToTradingCalendar(bars);
                if (bars.Count < 8)
                {
                    continue;
                }

                if (interval is not "minute")
                {
                    bars = ChartSessionMerger.EnsureInterval(bars, interval);
                }

                return bars;
            }
            catch
            {
                // try next path
            }
        }

        return [];
    }

    private static IEnumerable<string> ResolvePaths(string fileName)
    {
        yield return Path.Combine(AppContext.BaseDirectory, "data", fileName);
        yield return Path.Combine(Directory.GetCurrentDirectory(), "data", fileName);
        yield return Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "data", fileName);
    }
}