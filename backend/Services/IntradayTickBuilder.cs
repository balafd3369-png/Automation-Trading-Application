using TradeWithBeast.Models;

namespace TradeWithBeast.Services;

public static class IntradayTickBuilder
{
    private static readonly TimeZoneInfo Ist = IndiaStandardTime.Zone;

    public sealed record Tick(DateTimeOffset TimeIst, decimal Last);

    public static DateTime IstToday()
        => TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist).Date;

    // Grace period after session close: accept ticks up to 90 s after 15:30 IST
    // (they represent last-minute prices that arrive with slight network delay).
    private const int SessionCloseGraceSeconds = 90;

    /// <summary>
    /// Returns whether the current IST moment is within the live session OR within the
    /// 90-second grace window after close (for late-arriving last-minute tick batches).
    /// </summary>
    private static bool IsSessionOrGraceWindowNow(out DateTimeOffset nowIst, out bool isGrace)
        => IsSessionOrGraceWindowAt(DateTimeOffset.UtcNow, out nowIst, out isGrace);

    private static bool IsSessionOrGraceWindowAt(DateTimeOffset nowUtc, out DateTimeOffset nowIst, out bool isGrace)
    {
        nowIst = TimeZoneInfo.ConvertTime(nowUtc, Ist);
        if (!NseCashSession.IsTradingDay(DateOnly.FromDateTime(nowIst.Date)))
        {
            isGrace = false;
            return false;
        }
        var minutes = nowIst.Hour * 60 + nowIst.Minute;
        if (minutes >= 9 * 60 + 15 && minutes < 15 * 60 + 30)
        {
            isGrace = false;
            return true;    // normal session
        }
        // Grace window: 15:30:00 – 15:31:30 IST
        var sessionEnd  = nowIst.Date.AddHours(15).AddMinutes(30);
        var graceEnd    = sessionEnd.AddSeconds(SessionCloseGraceSeconds);
        var graceActive = nowIst >= sessionEnd && nowIst <= graceEnd;
        isGrace = graceActive;
        return graceActive;
    }

    public static void Record(List<Tick> ticks, decimal last)
    {
        if (last <= 0)
        {
            return;
        }

        if (!IsSessionOrGraceWindowNow(out var nowIst, out var isGrace))
        {
            return;
        }

        if (ticks.Count > 0)
        {
            var firstDay = ticks[0].TimeIst.Date;
            if (firstDay != nowIst.Date)
            {
                ticks.Clear();
            }
        }

        // During grace window clamp timestamp to 15:29:59 so bar-building filter still picks it up.
        DateTimeOffset tickTime;
        if (isGrace)
        {
            var clampedLocal = nowIst.Date.AddHours(15).AddMinutes(29).AddSeconds(59);
            tickTime = new DateTimeOffset(
                DateTime.SpecifyKind(clampedLocal, DateTimeKind.Unspecified),
                Ist.GetUtcOffset(clampedLocal));
        }
        else
        {
            tickTime = nowIst;
        }

        ticks.Add(new Tick(tickTime, last));
        if (ticks.Count > 8000)
        {
            ticks.RemoveRange(0, ticks.Count - 8000);
        }
    }

    public static List<ChartBar> BuildBars(IReadOnlyList<Tick> ticks, string interval, decimal todayOpen)
        => BuildBars(ticks, interval, todayOpen, DateTimeOffset.UtcNow);

    public static List<ChartBar> BuildBars(IReadOnlyList<Tick> ticks, string interval, decimal todayOpen, DateTimeOffset nowUtc)
    {
        if (ticks.Count == 0 || !IsSessionOrGraceWindowAt(nowUtc, out var nowIst, out _))
        {
            return [];
        }

        var step = ChartSessionMerger.StepMinutes(interval);
        var today = nowIst.Date;
        var sessionStart = today.AddHours(9).AddMinutes(15);
        var sessionEnd = today.AddHours(15).AddMinutes(30);
        var sessionTicks = ticks
            .Where(t => t.TimeIst.Date == today && t.TimeIst >= sessionStart && t.TimeIst < sessionEnd)
            .OrderBy(t => t.TimeIst)
            .ToList();
        if (sessionTicks.Count == 0)
        {
            return [];
        }

        var grouped = sessionTicks
            .GroupBy(t => ChartSessionMerger.BucketStartIst(t.TimeIst, step).ToUnixTimeSeconds())
            .OrderBy(g => g.Key)
            .ToList();
        var bars = new List<ChartBar>(grouped.Count);
        var sessionOpenBucket = ChartSessionMerger.BucketStartIst(
            new DateTimeOffset(DateTime.SpecifyKind(sessionStart, DateTimeKind.Unspecified), Ist.GetUtcOffset(sessionStart)),
            step);

        for (var i = 0; i < grouped.Count; i++)
        {
            var g = grouped[i];
            var rows = g.OrderBy(t => t.TimeIst).ToList();
            var bucketStart = DateTimeOffset.FromUnixTimeSeconds(g.Key);
            var open = todayOpen > 0 && bucketStart == sessionOpenBucket
                ? todayOpen
                : rows[0].Last;
            var high = Math.Max(open, rows.Max(r => r.Last));
            var low = Math.Min(open, rows.Min(r => r.Last));
            var close = rows[^1].Last;
            bars.Add(new ChartBar(g.Key, open, high, low, close));
        }

        return bars;
    }

    // ── MCX commodity variants ──────────────────────────────────────────

    /// <summary>Record a tick for an MCX commodity (09:00–23:30 IST gate instead of NSE 09:15–15:30).</summary>
    public static void RecordMcx(List<Tick> ticks, decimal last)
    {
        if (last <= 0 || !McxTradingSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Ist);
        if (ticks.Count > 0)
        {
            var firstDay = ticks[0].TimeIst.Date;
            if (firstDay != nowIst.Date)
            {
                ticks.Clear();
            }
        }

        ticks.Add(new Tick(nowIst, last));
        if (ticks.Count > 8000)
        {
            ticks.RemoveRange(0, ticks.Count - 8000);
        }
    }

    /// <summary>Build intraday bars from MCX ticks (09:00 session anchor, 09:00–23:30 window).</summary>
    public static List<ChartBar> BuildBarsForMcx(IReadOnlyList<Tick> ticks, string interval, decimal todayOpen)
    {
        if (ticks.Count == 0 || !McxTradingSession.IsLiveIntradayWindowNow())
        {
            return [];
        }

        var step = ChartSessionMerger.StepMinutes(interval);
        var today = IstToday();
        var sessionStart = today.AddHours(McxTradingSession.SessionOpenMinutes / 60);
        var sessionEnd = today.AddHours(McxTradingSession.SessionCloseMinutes / 60)
                               .AddMinutes(McxTradingSession.SessionCloseMinutes % 60);

        var sessionTicks = ticks
            .Where(t => t.TimeIst.Date == today && t.TimeIst >= sessionStart && t.TimeIst < sessionEnd)
            .OrderBy(t => t.TimeIst)
            .ToList();

        if (sessionTicks.Count == 0)
        {
            return [];
        }

        var grouped = sessionTicks
            .GroupBy(t => ChartSessionMerger.BucketStartIstForSession(
                t.TimeIst, step, McxTradingSession.SessionOpenMinutes).ToUnixTimeSeconds())
            .OrderBy(g => g.Key)
            .ToList();

        var sessionStartDto = new DateTimeOffset(
            DateTime.SpecifyKind(sessionStart, DateTimeKind.Unspecified),
            Ist.GetUtcOffset(sessionStart));
        var sessionOpenBucket = ChartSessionMerger.BucketStartIstForSession(
            sessionStartDto, step, McxTradingSession.SessionOpenMinutes);

        var bars = new List<ChartBar>(grouped.Count);
        foreach (var g in grouped)
        {
            var rows = g.OrderBy(t => t.TimeIst).ToList();
            var bucketStart = DateTimeOffset.FromUnixTimeSeconds(g.Key);
            var open = todayOpen > 0 && bucketStart == sessionOpenBucket ? todayOpen : rows[0].Last;
            var high = Math.Max(open, rows.Max(r => r.Last));
            var low = Math.Min(open, rows.Min(r => r.Last));
            var close = rows[^1].Last;
            bars.Add(new ChartBar(g.Key, open, high, low, close));
        }

        return bars;
    }

    // ────────────────────────────────────────────────────────────────────

    public static void BootstrapFromOpen(
        List<Tick> ticks,
        decimal todayOpen,
        decimal liveLast,
        DateTimeOffset? nowUtc = null,
        int stepMinutes = 1)
    {
        if (todayOpen <= 0 || liveLast <= 0 || ticks.Count >= 12)
        {
            return;
        }

        stepMinutes = Math.Clamp(stepMinutes, 1, 60);
        var nowIst = TimeZoneInfo.ConvertTime(nowUtc ?? DateTimeOffset.UtcNow, Ist);
        var sessionStart = nowIst.Date.AddHours(9).AddMinutes(15);
        var sessionEnd = nowIst.Date.AddHours(15).AddMinutes(30);
        if (nowIst < sessionStart || nowIst >= sessionEnd)
        {
            return;
        }

        var minutes = Math.Max(1, (int)(nowIst - sessionStart).TotalMinutes);
        ticks.Clear();
        var steps = Math.Max(1, minutes / stepMinutes);
        for (var i = 0; i <= steps; i++)
        {
            var m = Math.Min(minutes, i * stepMinutes);
            var t = sessionStart.AddMinutes(m);
            var frac = (decimal)m / minutes;
            var price = todayOpen + (liveLast - todayOpen) * frac;
            ticks.Add(new Tick(new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), Ist.GetUtcOffset(t)), price));
        }
    }
}
