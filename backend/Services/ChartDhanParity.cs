using Microsoft.Extensions.Logging;
using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

/// <summary>Dhan chart OHLC: historical immutable; only the active forming bar may track LTP.</summary>
public static class ChartDhanParity
{
    private const decimal OhlcTolerance = 0.0001m;

    /// <summary>Tracks whether OHLC may legally be labeled <see cref="ChartSource.Dhan"/>.</summary>
    public readonly record struct DhanBarProvenance(
        bool LoadedFromNativeDhanInterval,
        bool Resampled,
        bool TickBuilt,
        bool MStockOrBrokerMerge,
        bool SyntheticPath,
        bool MixedCacheMerge)
    {
        public static DhanBarProvenance TrustedNativeDhanLoad { get; } = new(
            LoadedFromNativeDhanInterval: true,
            Resampled: false,
            TickBuilt: false,
            MStockOrBrokerMerge: false,
            SyntheticPath: false,
            MixedCacheMerge: false);

        public static DhanBarProvenance TrustedDhanCacheReplay { get; } = TrustedNativeDhanLoad;
    }

    /// <summary>
    /// Runtime assertion: every visible bar must have originated from native Dhan OHLC (no resample/tick/MStock/mixed cache).
    /// </summary>
    public static bool AssertAllBarsOriginatedFromDhan(
        DhanBarProvenance provenance,
        int barCount,
        ILogger? log = null)
    {
        if (barCount == 0)
        {
            return true;
        }

        var ok = provenance.LoadedFromNativeDhanInterval
            && !provenance.Resampled
            && !provenance.TickBuilt
            && !provenance.MStockOrBrokerMerge
            && !provenance.SyntheticPath
            && !provenance.MixedCacheMerge;

        if (!ok)
        {
            log?.LogWarning(
                "Dhan source integrity FAILED (bars={BarCount}): native={Native}, resampled={Resampled}, tick={Tick}, mstock={Mstock}, synthetic={Synth}, mixedCache={Mixed}.",
                barCount,
                provenance.LoadedFromNativeDhanInterval,
                provenance.Resampled,
                provenance.TickBuilt,
                provenance.MStockOrBrokerMerge,
                provenance.SyntheticPath,
                provenance.MixedCacheMerge);
        }

        return ok;
    }

    public static ChartSource EnforceDhanChartSource(
        ChartSource declared,
        DhanBarProvenance provenance,
        int barCount,
        ILogger? log = null)
    {
        if (declared != ChartSource.Dhan)
        {
            return declared;
        }

        return AssertAllBarsOriginatedFromDhan(provenance, barCount, log)
            ? ChartSource.Dhan
            : ChartSource.Synthetic;
    }

    public static List<ChartBar> PrepareDhanBars(
        IReadOnlyList<ChartBar> bars,
        decimal liveLast,
        string interval,
        bool patchFormingBar)
    {
        var ordered = bars
            .Where(b => b.Open > 0 && b.Close > 0 && b.High >= b.Low)
            .OrderBy(b => b.Time)
            .ToList();
        var clean = new List<ChartBar>(ordered.Count);
        foreach (var bar in ordered)
        {
            if (clean.Count > 0 && clean[^1].Time == bar.Time)
            {
                clean[^1] = bar;
            }
            else
            {
                clean.Add(bar);
            }
        }

        if (!patchFormingBar || clean.Count == 0 || liveLast <= 0)
        {
            return clean;
        }

        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return clean;
        }

        var tail = clean[^1];
        if (NseCashSession.BarIstDate(tail.Time) != NseCashSession.IstToday())
        {
            return clean;
        }

        var before = clean.ToList();
        clean[^1] = PatchFormingBarFromLtp(tail, liveLast);
        AssertHistoricalBarsUnchanged(before, clean, null);
        return clean;
    }

    public static ChartBar PatchFormingBarFromLtp(ChartBar tail, decimal liveLast, ILogger? log = null)
        => PatchFormingBarFromLtp(tail, liveLast, NseCashSession.IstNow(), log);

    public static ChartBar PatchFormingBarFromLtp(ChartBar tail, decimal liveLast, DateTimeOffset nowIst, ILogger? log = null)
    {
        if (liveLast <= 0)
        {
            return tail;
        }

        if (!NseCashSession.IsLiveIntradayWindow(nowIst))
        {
            return tail;
        }

        if (!NseCashSession.IsAllowedIntradayBarUnix(tail.Time, nowIst))
        {
            log?.LogError(
                "INTRADAY-BAR-REJECT PatchFormingBarFromLtp: tail time unix {Unix} not in live session.",
                tail.Time);
            return tail;
        }

        return new ChartBar(
            tail.Time,
            tail.Open,
            Math.Max(tail.High, liveLast),
            Math.Min(tail.Low > 0 ? tail.Low : liveLast, liveLast),
            liveLast);
    }

    public static bool AssertHistoricalBarsUnchanged(
        IReadOnlyList<ChartBar> before,
        IReadOnlyList<ChartBar> after,
        ILogger? log = null)
    {
        if (before.Count != after.Count)
        {
            log?.LogWarning(
                "Dhan parity: bar count changed {Before} → {After} (historical mutation blocked).",
                before.Count,
                after.Count);
            return false;
        }

        for (var i = 0; i < before.Count - 1; i++)
        {
            if (!BarsEqual(before[i], after[i]))
            {
                log?.LogWarning(
                    "Dhan parity: historical bar {Index} at {Time} was modified.",
                    i,
                    before[i].Time);
                return false;
            }
        }

        return true;
    }

    public static DhanParityValidationResult ValidateAgainstDhan(
        IReadOnlyList<ChartBar> chart,
        IReadOnlyList<ChartBar> dhan)
    {
        var differences = new List<DhanParityDifference>();
        var chartMap = chart.GroupBy(b => b.Time).ToDictionary(g => g.Key, g => g.Last());
        var dhanMap = dhan.GroupBy(b => b.Time).ToDictionary(g => g.Key, g => g.Last());

        foreach (var key in dhanMap.Keys.Union(chartMap.Keys).OrderBy(k => k))
        {
            dhanMap.TryGetValue(key, out var d);
            chartMap.TryGetValue(key, out var c);
            if (d is null)
            {
                differences.Add(new DhanParityDifference(key, "missing_dhan", null, c));
                continue;
            }

            if (c is null)
            {
                differences.Add(new DhanParityDifference(key, "missing_chart", d, null));
                continue;
            }

            if (!BarsEqual(d, c, OhlcTolerance))
            {
                differences.Add(new DhanParityDifference(key, "ohlc", d, c));
            }
        }

        return new DhanParityValidationResult(
            differences.Count == 0 ? "PASS" : "FAIL",
            chartMap.Count,
            dhanMap.Count,
            differences);
    }

    private static bool BarsEqual(ChartBar a, ChartBar b, decimal tol = 0.05m) =>
        a.Time == b.Time
        && Math.Abs(a.Open - b.Open) <= tol
        && Math.Abs(a.High - b.High) <= tol
        && Math.Abs(a.Low - b.Low) <= tol
        && Math.Abs(a.Close - b.Close) <= tol;

    public sealed record DhanParityDifference(long TimeUnix, string Kind, ChartBar? Dhan, ChartBar? Chart);

    public sealed record DhanParityValidationResult(
        string Status,
        int ChartBars,
        int DhanBars,
        IReadOnlyList<DhanParityDifference> Differences);
}