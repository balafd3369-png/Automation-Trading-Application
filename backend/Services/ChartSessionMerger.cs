using System.Globalization;
using TradeWithBeast.Broker;
using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

public static class ChartSessionMerger
{
    private static readonly TimeZoneInfo Ist = IndiaStandardTime.Zone;

    public static DateTime IstToday()
        => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist).Date;

    public static DateTimeOffset IstNow()
        => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist);

    /// <summary>NSE/BSE cash session: trading day + 09:15–15:30 IST (exclusive end).</summary>
    public static bool IsCashSessionOpen(DateTimeOffset timeIst) =>
        NseCashSession.IsLiveIntradayWindow(timeIst);

    public static DateTimeOffset SessionEndIst(DateTime istDate)
    {
        var local = istDate.AddHours(15).AddMinutes(30);
        return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Ist.GetUtcOffset(local));
    }

    public static DateTimeOffset SessionStartIst(DateTime istDate)
    {
        var local = istDate.AddHours(9).AddMinutes(15);
        return new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), Ist.GetUtcOffset(local));
    }

    public static DateTimeOffset ParseIst(string raw)
    {
        var text = raw.Trim();
        // m.Stock intraday sends "2026-12-14T10:15:00+05" — the IST offset truncated to whole hours.
        // Reading it as +05:00 shifts every bar 30 minutes late, so treat the wall-clock time as IST.
        if (text.EndsWith("+05", StringComparison.Ordinal))
        {
            text = text[..^3].Replace('T', ' ');
        }

        var formats = new[] { "yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd H:mm:ss" };
        if (!DateTime.TryParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            return DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);
        }

        var unspecified = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        return new DateTimeOffset(unspecified, Ist.GetUtcOffset(unspecified));
    }

    public static List<ChartBar> ToBars(IReadOnlyList<DayCandle> candles) =>
        candles
            .GroupBy(c => c.Time.ToUnixTimeSeconds())
            .Select(g => g.Last())
            .OrderBy(c => c.Time)
            .Select(c => new ChartBar(c.Time.ToUnixTimeSeconds(), c.Open, c.High, c.Low, c.Close))
            .ToList();

    public static bool LastBarIsToday(IReadOnlyList<ChartBar> bars)
    {
        if (bars.Count == 0)
        {
            return false;
        }

        var last = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(bars[^1].Time), Ist).Date;
        return last >= IstToday();
    }

    public static int StepMinutes(string interval) =>
        interval switch
        {
            "minute" => 1,
            "5minute" => 5,
            "15minute" => 15,
            "60minute" => 60,
            _ => 5,
        };

    public static DateTimeOffset BucketStartIst(DateTimeOffset timeIst, int stepMinutes)
    {
        var sessionStart = timeIst.Date.AddHours(9).AddMinutes(15);
        var minutesFromSession = Math.Max(0, (int)(timeIst - sessionStart).TotalMinutes);
        var bucketIndex = minutesFromSession / stepMinutes;
        var bucketLocal = sessionStart.AddMinutes(bucketIndex * stepMinutes);
        return new DateTimeOffset(bucketLocal, Ist.GetUtcOffset(bucketLocal));
    }

    /// <summary>Bucket start relative to a caller-supplied session open (in minutes-from-midnight).</summary>
    /// <param name="sessionStartMinutes">Session open in minutes from midnight, e.g. 9*60+15 for NSE, 9*60 for MCX.</param>
    public static DateTimeOffset BucketStartIstForSession(DateTimeOffset timeIst, int stepMinutes, int sessionStartMinutes)
    {
        var sessionStart = timeIst.Date
            .AddHours(sessionStartMinutes / 60)
            .AddMinutes(sessionStartMinutes % 60);
        var minutesFromSession = Math.Max(0, (int)(timeIst.DateTime - sessionStart).TotalMinutes);
        var bucketIndex = minutesFromSession / stepMinutes;
        var bucketLocal = sessionStart.AddMinutes(bucketIndex * stepMinutes);
        return new DateTimeOffset(bucketLocal, Ist.GetUtcOffset(bucketLocal));
    }

    public static List<ChartBar> ResampleToday(IReadOnlyList<DayCandle> minuteCandles, string interval)
    {
        var today = IstToday();
        var step = StepMinutes(interval);
        var todayMinute = minuteCandles
            .Where(c => TimeZoneInfo.ConvertTime(c.Time, Ist).Date == today)
            .OrderBy(c => c.Time)
            .ToList();
        if (todayMinute.Count == 0)
        {
            return [];
        }

        return todayMinute
            .GroupBy(c => BucketStartIst(TimeZoneInfo.ConvertTime(c.Time, Ist), step).ToUnixTimeSeconds())
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.OrderBy(c => c.Time).ToList();
                return new ChartBar(
                    g.Key,
                    rows[0].Open,
                    rows.Max(r => r.High),
                    rows.Min(r => r.Low),
                    rows[^1].Close);
            })
            .ToList();
    }

    /// <summary>Completed + forming intraday buckets from 09:15 IST through <paramref name="nowIst"/>.</summary>
    public static int MinExpectedTodayBars(DateTimeOffset nowIst, string interval)
    {
        var sessionStart = SessionStartIst(nowIst.Date);
        if (nowIst < sessionStart)
        {
            return 0;
        }

        var sessionEnd = SessionEndIst(nowIst.Date);
        var effective = nowIst < sessionEnd ? nowIst : sessionEnd;
        var step = StepMinutes(interval);
        var minutes = (int)(effective - sessionStart).TotalMinutes;
        if (minutes < 0)
        {
            return 0;
        }

        return (minutes / step) + 1;
    }

    public static List<ChartBar> MergeHistoricalWithToday(IReadOnlyList<ChartBar> historical, IReadOnlyList<ChartBar> todayBars)
    {
        var today = IstToday();
        var merged = historical
            .Where(b => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), Ist).Date < today)
            .ToList();
        merged.AddRange(todayBars);
        return merged.OrderBy(b => b.Time).ToList();
    }

    /// <summary>
    /// Before 09:15 IST, drop same-calendar-day intraday bars (avoids phantom "today" candles after midnight).
    /// </summary>
    public static List<ChartBar> TrimIntradayBarsBeforeSessionOpen(IReadOnlyList<ChartBar> bars)
    {
        if (bars.Count == 0)
        {
            return [];
        }

        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist);
        var sessionStart = nowIst.Date.AddHours(9).AddMinutes(15);
        if (nowIst >= sessionStart)
        {
            return bars.ToList();
        }

        var today = nowIst.Date;
        return bars
            .Where(b => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), Ist).Date < today)
            .ToList();
    }

    /// <summary>Drop any bar after the last cash session that may have traded (no Sat/Sun/holiday/future).</summary>
    public static List<ChartBar> TrimIntradayAfterLastTradedSession(IReadOnlyList<ChartBar> bars)
    {
        if (bars.Count == 0)
        {
            return [];
        }

        var lastSession = NseCashSession.LastTradedSessionDate();
        return bars
            .Where(b => NseCashSession.BarIstDate(b.Time) <= lastSession)
            .OrderBy(b => b.Time)
            .ToList();
    }

    /// <summary>Drop weekend/holiday intraday bars and today's phantom session when the exchange is closed.</summary>
    public static List<ChartBar> FilterIntradayToTradingCalendar(IReadOnlyList<ChartBar> bars)
    {
        if (bars.Count == 0)
        {
            return [];
        }

        var today = NseCashSession.IstToday();
        var marketOpenToday = NseCashSession.IsTradingDay(today);
        return bars
            .Where(b =>
            {
                var barDay = NseCashSession.BarIstDate(b.Time);
                if (!NseCashSession.IsTradingDay(barDay))
                {
                    return false;
                }

                if (!marketOpenToday && barDay == today)
                {
                    return false;
                }

                return true;
            })
            .ToList();
    }

    public static List<ChartBar> BuildCurrentBar(SymbolSnapshot snap, string interval, decimal liveLast)
    {
        if (liveLast <= 0 || !NseCashSession.IsLiveIntradayWindowNow())
        {
            return [];
        }

        var nowIst = IstNow();
        if (!IsCashSessionOpen(nowIst))
        {
            return [];
        }

        var step = StepMinutes(interval);
        var bucket = BucketStartIst(nowIst, step);
        var open = snap.TodayOpen > 0 ? snap.TodayOpen : liveLast;
        var high = Math.Max(open, liveLast);
        var low = Math.Min(open, liveLast);
        return [new ChartBar(bucket.ToUnixTimeSeconds(), open, high, low, liveLast)];
    }

    /// <summary>Aggregate intraday bars into NSE session buckets (09:15 anchor).</summary>
    public static List<ChartBar> ResampleBars(IReadOnlyList<ChartBar> bars, string interval)
    {
        if (interval is "minute" or "day" || bars.Count == 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var step = StepMinutes(interval);
        return bars
            .GroupBy(b =>
                BucketStartIst(TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), Ist), step)
                    .ToUnixTimeSeconds())
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.OrderBy(b => b.Time).ToList();
                return new ChartBar(
                    g.Key,
                    rows[0].Open,
                    rows.Max(r => r.High),
                    rows.Min(r => r.Low),
                    rows[^1].Close);
            })
            .ToList();
    }

    /// <summary>True when median bar spacing is finer than the requested interval (broker sent 1m for 5m/15m/1h).</summary>
    public static bool NeedsResample(IReadOnlyList<ChartBar> bars, string interval)
    {
        if (interval is "minute" or "day" || bars.Count < 3)
        {
            return false;
        }

        var expectedSec = StepMinutes(interval) * 60;
        var deltas = new List<int>();
        var limit = Math.Min(bars.Count, 40);
        var ordered = bars.OrderBy(b => b.Time).ToList();
        for (var i = 1; i < limit; i++)
        {
            deltas.Add((int)(ordered[i].Time - ordered[i - 1].Time));
        }

        if (deltas.Count == 0)
        {
            return false;
        }

        deltas.Sort();
        var median = deltas[deltas.Count / 2];
        return median < (int)(expectedSec * 0.6);
    }

    public static List<ChartBar> EnsureInterval(IReadOnlyList<ChartBar> bars, string interval) =>
        NeedsResample(bars, interval) ? ResampleBars(bars, interval) : bars.OrderBy(b => b.Time).ToList();

    /// <summary>Timescale/Platform reads: trading calendar + session window + interval alignment.</summary>
    /// <param name="symbol">Optional symbol name; when recognised as an MCX commodity, MCX session rules are applied.</param>
    public static List<ChartBar> SanitizePlatformChartBars(IReadOnlyList<ChartBar> bars, string interval, string symbol = "")
    {
        if (bars.Count == 0)
        {
            return [];
        }

        if (interval.Equals("day", StringComparison.OrdinalIgnoreCase))
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        if (TradeWithBeast.Services.MarketData.CommodityUniverse.IsCommodity(symbol))
        {
            return SanitizePlatformChartBarsForMcx(bars, interval);
        }

        var list = bars.OrderBy(b => b.Time).ToList();
        list = FilterIntradayToTradingCalendar(list);
        list = TrimIntradayBarsBeforeSessionOpen(list);
        list = TrimIntradayAfterLastTradedSession(list);
        list = EnsureInterval(list, interval);
        list = list.Select(b => ChartBarSanitizer.ClampWicks(b, interval)).ToList();
        // Strip broker-generated phantom bars: trailing end-of-session bars where the broker
        // fills untraded minutes with the last-known price (all OHLC identical, hairline range).
        list = StripTrailingPhantomBars(list);
        return list;
    }

    /// <summary>
    /// Removes trailing "phantom" candles injected by the broker for untraded periods at session end.
    /// A phantom bar is one where the broker simply repeats the last known price as OHLC, creating
    /// a hairline candle with |High−Low| ≤ 0.1 AND the bar is identical to its predecessor.
    /// We strip consecutive runs of such bars from the TAIL of the last session only, preserving
    /// all genuine doji candles in the body of the chart.
    /// </summary>
    public static List<ChartBar> StripTrailingPhantomBars(List<ChartBar> bars)
    {
        if (bars.Count < 2)
        {
            return bars;
        }

        // Only strip tail bars from the latest IST date in the chart.
        var nowIst    = IstNow();
        var lastIstDate = NseCashSession.BarIstDate(bars[^1].Time);

        // Don't strip anything from fully-historical sessions (older than today).
        if (lastIstDate < DateOnly.FromDateTime(nowIst.Date))
        {
            return bars;
        }

        // A bar is a phantom if it is completely flat (H−L ≤ 0.10) AND identical to its predecessor.
        // We also require at least 2 consecutive matches so a genuine lone doji is never removed.
        var cutIndex = bars.Count;
        for (var i = bars.Count - 1; i >= 1; i--)
        {
            var cur  = bars[i];
            var prev = bars[i - 1];

            // Must be from the last session date.
            if (NseCashSession.BarIstDate(cur.Time) != lastIstDate)
            {
                break;
            }

            var range = cur.High - cur.Low;
            var isFlat = range <= 0.10m
                && cur.Open  == prev.Close          // opens at previous close (forward-fill)
                && cur.Open  == cur.Close           // body-less
                && Math.Abs(cur.High - cur.Open) <= 0.10m
                && Math.Abs(cur.Low  - cur.Open) <= 0.10m;

            if (isFlat)
            {
                cutIndex = i;
            }
            else
            {
                break;
            }
        }

        // Only strip if 2+ consecutive phantoms were found (never strip a lone doji).
        if (cutIndex <= bars.Count - 2)
        {
            return bars.GetRange(0, cutIndex);
        }

        return bars;
    }

    // ── MCX commodity helpers ────────────────────────────────────────────

    /// <summary>
    /// Sanitize Platform chart bars for MCX commodities (09:00–23:30 session, Mon–Fri, no NSE holiday list).
    /// </summary>
    private static List<ChartBar> SanitizePlatformChartBarsForMcx(IReadOnlyList<ChartBar> bars, string interval)
    {
        if (bars.Count == 0)
        {
            return [];
        }

        if (interval.Equals("day", StringComparison.OrdinalIgnoreCase))
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var list = bars
            .Where(b => McxTradingSession.IsAllowedIntradayBarUnix(b.Time))
            .OrderBy(b => b.Time)
            .ToList();

        list = EnsureIntervalForSession(list, interval, McxTradingSession.SessionOpenMinutes);
        list = list.Select(b => ChartBarSanitizer.ClampWicks(b, interval)).ToList();
        return list;
    }

    private static List<ChartBar> ResampleBarsForSession(IReadOnlyList<ChartBar> bars, string interval, int sessionStartMinutes)
    {
        if (interval is "minute" or "day" || bars.Count == 0)
        {
            return bars.OrderBy(b => b.Time).ToList();
        }

        var step = StepMinutes(interval);
        return bars
            .GroupBy(b =>
                BucketStartIstForSession(
                    TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), Ist),
                    step,
                    sessionStartMinutes)
                    .ToUnixTimeSeconds())
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.OrderBy(b => b.Time).ToList();
                return new ChartBar(g.Key, rows[0].Open, rows.Max(r => r.High), rows.Min(r => r.Low), rows[^1].Close);
            })
            .ToList();
    }

    private static List<ChartBar> EnsureIntervalForSession(IReadOnlyList<ChartBar> bars, string interval, int sessionStartMinutes) =>
        NeedsResample(bars, interval)
            ? ResampleBarsForSession(bars, interval, sessionStartMinutes)
            : bars.OrderBy(b => b.Time).ToList();
}
