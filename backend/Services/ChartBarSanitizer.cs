using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

public static class ChartBarSanitizer
{
    /// <summary>Clamp corrupt broker/API wicks so one bad tick cannot paint a vertical line.</summary>
    public static ChartBar ClampWicks(ChartBar bar, string interval)
    {
        var open = bar.Open > 0 ? bar.Open : bar.Close;
        var close = bar.Close > 0 ? bar.Close : open;
        var bodyHigh = Math.Max(open, close);
        var bodyLow = Math.Min(open, close);
        var mid = (bodyHigh + bodyLow) / 2m;
        if (mid <= 0)
        {
            return bar;
        }

        var maxPct = interval switch
        {
            "minute" => 0.0035m,
            "15minute" => 0.01m,
            "60minute" => 0.02m,
            "day" => 0.05m,
            _ => 0.007m,
        };
        var limit = Math.Max(mid * maxPct, 2m);
        var high = Math.Min(bar.High > 0 ? bar.High : bodyHigh, bodyHigh + limit);
        var low = Math.Max(bar.Low > 0 ? bar.Low : bodyLow, bodyLow - limit);
        if (high <= low)
        {
            high = bodyHigh + 0.05m;
            low = bodyLow - 0.05m;
        }

        return new ChartBar(bar.Time, open, high, low, close);
    }

    /// <summary>Keep Dhan OHLC as-is (tv.dhan.co parity); only dedupe and sync forming bar to LTP.</summary>
    public static List<ChartBar> SanitizeIntradayDhanFaithful(
        IReadOnlyList<ChartBar> bars,
        string interval,
        decimal liveLast)
    {
        var ordered = bars
            .Where(b => b.Open > 0 && b.Close > 0 && b.High >= b.Low)
            .OrderBy(b => b.Time)
            .ToList();
        var clean = new List<ChartBar>(ordered.Count);
        foreach (var bar in ordered)
        {
            var last = clean.Count > 0 ? clean[^1] : null;
            if (last is not null && last.Time == bar.Time)
            {
                clean[^1] = bar;
            }
            else
            {
                clean.Add(bar);
            }
        }

        if (clean.Count == 0 || liveLast <= 0)
        {
            return clean;
        }

        var tail = clean[^1];
        if (NseCashSession.BarIstDate(tail.Time) != NseCashSession.IstToday())
        {
            return clean;
        }

        var todayCloses = clean
            .Where(b => NseCashSession.BarIstDate(b.Time) == NseCashSession.IstToday())
            .Select(b => b.Close)
            .Where(c => c > 0)
            .ToList();
        var sessionMedian = todayCloses.Count >= 4
            ? todayCloses.OrderBy(c => c).ElementAt(todayCloses.Count / 2)
            : tail.Close;
        var sessionDrift = Math.Abs(sessionMedian - liveLast) / liveLast;
        var tailDrift = Math.Abs(tail.Close - liveLast) / liveLast;
        if (sessionDrift <= 0.0035m
            && (NseCashSession.IsLiveIntradayWindowNow() || tailDrift > 0.002m))
        {
            clean[^1] = new ChartBar(
                tail.Time,
                tail.Open,
                Math.Max(tail.High, liveLast),
                Math.Min(tail.Low > 0 ? tail.Low : liveLast, liveLast),
                liveLast);
        }

        return clean;
    }

    /// <summary>
    /// Option premiums move ±50% in a session, so the index-tuned rescale / anchor / open-spike /
    /// wick-clamp repairs would rewrite genuine candles. Keep broker OHLC; only dedupe and keep
    /// bars inside the 09:15–15:30 IST session (m.Stock also returns post-close F&amp;O bars).
    /// </summary>
    public static List<ChartBar> SanitizeOptionBars(IReadOnlyList<ChartBar> bars, string interval)
    {
        var clean = new List<ChartBar>(bars.Count);
        foreach (var bar in bars
                     .Where(b => b.Open > 0 && b.Close > 0 && b.High >= b.Low)
                     .OrderBy(b => b.Time))
        {
            if (interval != "day" && !NseCashSession.IsAllowedIntradayBarUnix(bar.Time))
            {
                continue;
            }

            if (clean.Count > 0 && clean[^1].Time == bar.Time)
            {
                clean[^1] = bar;
            }
            else
            {
                clean.Add(bar);
            }
        }

        return clean;
    }

    public static List<ChartBar> SanitizeIntraday(
        IReadOnlyList<ChartBar> bars,
        string interval,
        decimal liveLast,
        decimal sessionOpen = 0)
    {
        var ordered = bars.OrderBy(b => b.Time).ToList();
        ordered = TryRescaleUniformDrift(ordered, liveLast);
        ordered = FixSessionOpenSpikeBars(ordered, liveLast, sessionOpen, interval);
        ordered = ordered.Select(b => RepairBarOhlcToAnchor(b, liveLast)).ToList();

        var clean = new List<ChartBar>(ordered.Count);
        foreach (var bar in ordered)
        {
            clean.Add(ClampWicks(bar, interval));
        }

        if (clean.Count == 0 || liveLast <= 0)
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

        var patched = ClampWicks(
            tail with
            {
                Close = liveLast,
                High = Math.Max(tail.High, liveLast),
                Low = Math.Min(tail.Low, liveLast),
            },
            interval);
        clean[^1] = patched;
        return clean;
    }

    /// <summary>
    /// Drop older sessions on the wrong scale but keep the full current IST session (option premiums can drift intraday).
    /// </summary>
    public static List<ChartBar> TrimIntradayHistoryToLiveAnchor(
        IReadOnlyList<ChartBar> bars,
        decimal liveAnchor,
        decimal maxDeviation = 0.22m)
    {
        if (bars.Count == 0)
        {
            return [];
        }

        var ordered = bars.OrderBy(b => b.Time).ToList();
        if (liveAnchor <= 0)
        {
            return ordered;
        }

        var today = NseCashSession.IstToday();
        var todayBars = ordered
            .Where(b => NseCashSession.BarIstDate(b.Time) == today)
            .ToList();
        if (todayBars.Count > 0)
        {
            var prior = ordered
                .Where(b => NseCashSession.BarIstDate(b.Time) < today)
                .Where(b => PriceNearAnchor(BarRepresentativePrice(b), liveAnchor, maxDeviation))
                .ToList();
            prior.AddRange(todayBars);
            return prior.OrderBy(b => b.Time).ToList();
        }

        return FilterChartBarsToLiveAnchor(ordered, liveAnchor, maxDeviation);
    }

    /// <summary>Uniform OHLC scale so the last bar close matches live LTP (offline/bundled history).</summary>
    public static List<ChartBar> ScaleAllBarsToAnchor(IReadOnlyList<ChartBar> bars, decimal liveAnchor)
    {
        if (bars.Count == 0 || liveAnchor <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var tail = bars[^1].Close;
        if (tail <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        if (Math.Abs(tail - liveAnchor) / liveAnchor <= 0.0035m)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var ratio = liveAnchor / tail;
        return bars
            .OrderBy(b => b.Time)
            .Select(b => new ChartBar(
                b.Time,
                b.Open * ratio,
                b.High * ratio,
                b.Low * ratio,
                b.Close * ratio))
            .ToList();
    }

    /// <summary>
    /// When an entire session is uniformly stale vs live LTP (e.g. Dhan cache from earlier in the day) but still on the right order of magnitude.
    /// </summary>
    public static List<ChartBar> TryRescaleStaleSessionToLive(IReadOnlyList<ChartBar> bars, decimal liveAnchor)
    {
        if (bars.Count == 0 || liveAnchor <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var tail = bars[^1];
        if (tail.Close <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var relDrift = Math.Abs(liveAnchor - tail.Close) / liveAnchor;
        if (relDrift is <= 0.0035m or >= 0.15m)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var ratio = liveAnchor / tail.Close;
        return bars
            .OrderBy(b => b.Time)
            .Select(b => new ChartBar(
                b.Time,
                b.Open * ratio,
                b.High * ratio,
                b.Low * ratio,
                b.Close * ratio))
            .ToList();
    }

    /// <summary>
    /// When broker returns an entire history chunk on a uniform wrong scale (e.g. NIFTY ~6.9k vs live ~25.5k), rescale OHLC.
    /// </summary>
    public static List<ChartBar> TryRescaleUniformDrift(
        IReadOnlyList<ChartBar> bars,
        decimal liveAnchor)
    {
        if (bars.Count < 3 || liveAnchor <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var ordered = bars.OrderBy(b => b.Time).ToList();
        var drifted = ordered
            .Where(b => !PriceNearAnchor(BarRepresentativePrice(b), liveAnchor, 0.12m))
            .ToList();
        if (drifted.Count < (int)(ordered.Count * 0.45m))
        {
            return ordered;
        }

        var prices = drifted
            .Select(BarRepresentativePrice)
            .Where(p => p > 0)
            .OrderBy(p => p)
            .ToList();
        var minDriftSamples = drifted.Count >= 12 ? 4 : 2;
        if (prices.Count < minDriftSamples)
        {
            return ordered;
        }

        var median = prices[prices.Count / 2];
        if (median <= 0)
        {
            return ordered;
        }

        var ratio = liveAnchor / median;
        if (ratio is < 1.35m or > 80m)
        {
            return ordered;
        }

        var aligned = prices.Count(p => PriceNearAnchor(p * ratio, liveAnchor, 0.12m));
        var minAligned = Math.Max(2, (int)(prices.Count * 0.72m));
        if (aligned < minAligned)
        {
            return ordered;
        }

        var scaled = new List<ChartBar>(ordered.Count);
        foreach (var bar in ordered)
        {
            if (PriceNearAnchor(BarRepresentativePrice(bar), liveAnchor, 0.12m))
            {
                scaled.Add(RepairBarOhlcToAnchor(bar, liveAnchor));
                continue;
            }

            scaled.Add(new ChartBar(
                bar.Time,
                bar.Open * ratio,
                bar.High * ratio,
                bar.Low * ratio,
                bar.Close * ratio));
        }

        return scaled;
    }

    public static List<DayCandle> TryRescaleUniformDrift(
        IReadOnlyList<DayCandle> candles,
        decimal liveAnchor)
    {
        if (candles.Count < 3 || liveAnchor <= 0)
        {
            return candles.ToList();
        }

        var ordered = candles.OrderBy(c => c.Time).ToList();
        var drifted = ordered
            .Where(c => !PriceNearAnchor(CandleRepresentativePrice(c), liveAnchor, 0.12m))
            .ToList();
        if (drifted.Count < (int)(ordered.Count * 0.45m))
        {
            return ordered;
        }

        var prices = drifted
            .Select(CandleRepresentativePrice)
            .Where(p => p > 0)
            .OrderBy(p => p)
            .ToList();
        var minDriftSamples = drifted.Count >= 12 ? 4 : 2;
        if (prices.Count < minDriftSamples)
        {
            return ordered;
        }

        var median = prices[prices.Count / 2];
        if (median <= 0)
        {
            return ordered;
        }

        var ratio = liveAnchor / median;
        if (ratio is < 1.35m or > 80m)
        {
            return ordered;
        }

        var aligned = prices.Count(p => PriceNearAnchor(p * ratio, liveAnchor, 0.12m));
        var minAligned = Math.Max(2, (int)(prices.Count * 0.72m));
        if (aligned < minAligned)
        {
            return ordered;
        }

        var scaled = new List<DayCandle>(ordered.Count);
        foreach (var candle in ordered)
        {
            if (PriceNearAnchor(CandleRepresentativePrice(candle), liveAnchor, 0.12m))
            {
                scaled.Add(candle);
                continue;
            }

            scaled.Add(new DayCandle(
                candle.Time,
                candle.Open * ratio,
                candle.High * ratio,
                candle.Low * ratio,
                candle.Close * ratio));
        }

        return scaled;
    }

    /// <summary>Fix a single bar whose close matches live but open/high/low were merged from a stale wrong-scale feed.</summary>
    public static ChartBar RepairBarOhlcToAnchor(ChartBar bar, decimal liveAnchor, decimal maxDeviation = 0.22m)
    {
        if (liveAnchor <= 0)
        {
            return bar;
        }

        var close = bar.Close > 0 ? bar.Close : bar.Open;
        if (!PriceNearAnchor(close, liveAnchor, maxDeviation))
        {
            return bar;
        }

        var open = bar.Open > 0 ? bar.Open : close;
        if (PriceNearAnchor(open, liveAnchor, maxDeviation))
        {
            return bar;
        }

        var repairedOpen = close;
        var high = Math.Max(bar.High > 0 ? bar.High : close, Math.Max(repairedOpen, close));
        var low = Math.Min(bar.Low > 0 ? bar.Low : close, Math.Min(repairedOpen, close));
        if (high <= low)
        {
            high = close + 0.05m;
            low = close - 0.05m;
        }

        return new ChartBar(bar.Time, repairedOpen, high, low, close);
    }

    /// <summary>Drop Dhan/broker history on the wrong scale (e.g. NIFTY ~7k vs live ~25k).</summary>
    /// <summary>Broker/Dhan first candle sometimes has stale open while close matches live — paints a vertical tower.</summary>
    public static List<ChartBar> FixSessionOpenSpikeBars(
        IReadOnlyList<ChartBar> bars,
        decimal liveAnchor,
        decimal todayOpen,
        string interval)
    {
        if (bars.Count == 0 || liveAnchor <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var ist = IndiaStandardTime.Zone;
        var today = NseCashSession.IstToday();
        var ordered = bars.OrderBy(b => b.Time).ToList();
        var result = new List<ChartBar>(ordered.Count);
        DateTime? priorDay = null;
        decimal? priorClose = null;

        foreach (var bar in ordered)
        {
            var barDay = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(bar.Time), ist).Date;
            var isFirstOfDay = priorDay is null || priorDay.Value != barDay;
            var repaired = bar;

            var close = bar.Close > 0 ? bar.Close : liveAnchor;
            if (isFirstOfDay && PriceNearAnchor(close, liveAnchor, 0.08m))
            {
                var refOpen = todayOpen > 0 && DateOnly.FromDateTime(barDay) == today
                    && PriceNearAnchor(todayOpen, liveAnchor, 0.06m)
                        ? todayOpen
                        : priorClose is > 0 && PriceNearAnchor(priorClose.Value, liveAnchor, 0.08m)
                            ? priorClose.Value
                            : close;
                var bodyHigh = Math.Max(refOpen, close);
                var bodyLow = Math.Min(refOpen, close);
                var mid = (bodyHigh + bodyLow) / 2m;
                var rangePct = mid > 0 && bar.High > bar.Low ? (bar.High - bar.Low) / mid : 0;
                var openDrifted = bar.Open > 0 && !PriceNearAnchor(bar.Open, refOpen, 0.045m);
                if (openDrifted || rangePct > 0.02m)
                {
                    repaired = new ChartBar(
                        bar.Time,
                        refOpen,
                        Math.Max(bodyHigh, close),
                        Math.Min(bodyLow, close),
                        close);
                }
            }

            result.Add(ClampWicks(repaired, interval));
            priorDay = barDay;
            priorClose = result[^1].Close;
        }

        return result;
    }

    public static List<ChartBar> FilterChartBarsToLiveAnchor(
        IReadOnlyList<ChartBar> bars,
        decimal liveAnchor,
        decimal maxDeviation = 0.22m)
    {
        if (bars.Count == 0 || liveAnchor <= 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var matched = bars
            .Where(b => PriceNearAnchor(BarRepresentativePrice(b), liveAnchor, maxDeviation))
            .OrderBy(b => b.Time)
            .ToList();
        return matched;
    }

    public static List<DayCandle> FilterDayCandlesToLiveAnchor(
        IReadOnlyList<DayCandle> candles,
        decimal liveAnchor,
        decimal maxDeviation = 0.22m)
    {
        if (candles.Count == 0 || liveAnchor <= 0)
        {
            return candles.ToList();
        }

        return candles
            .Where(c => PriceNearAnchor(CandleRepresentativePrice(c), liveAnchor, maxDeviation))
            .OrderBy(c => c.Time)
            .ToList();
    }

    private static decimal BarRepresentativePrice(ChartBar bar) =>
        bar.Close > 0 ? bar.Close : bar.Open > 0 ? bar.Open : bar.High;

    private static decimal CandleRepresentativePrice(DayCandle candle) =>
        candle.Close > 0 ? candle.Close : candle.Open > 0 ? candle.Open : candle.High;

    private static bool PriceNearAnchor(decimal price, decimal anchor, decimal maxDeviation) =>
        price > 0 && Math.Abs(price - anchor) / anchor <= maxDeviation;
}
