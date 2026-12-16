import { ChartBar } from './board.models';
import {
  drawingStorageKey,
  chartSeriesHasInvalidIntradayBars,
  chartCandlesTailOnlyChange,
  firstChangedCandle,
  istDateTime,
  mergeChartCandlesStable,
  boardDisplayLast,
  rescaleLastTradedSessionToAnchor,
  lastTradedSessionDateKey,
  clampIntradayBarWicks,
  ensureChartInterval,
  istSessionBucketStart,
  normalizeChartCandles,
  bollingerBands,
  extendTrendSegment,
  loadChartIndicatorPrefs,
  movingAverage,
  parseDrawings,
  relativeStrengthIndex,
  saveChartIndicatorPrefs,
  sanitizeChartCandles,
  sessionStartBars,
  chartBarSpacingForLogicalSpan,
  chartPlotWidthFromHost,
  mapIntradayCandlesToLightweightTimes,
  dropChartScaleOutliers,
} from './chart-ui.util';

function bars(values: number[], start = Date.UTC(2026, 8, 15, 3, 45) / 1000): ChartBar[] {
  return values.map((close, index) => ({
    time: start + index * 60,
    open: close,
    high: close,
    low: close,
    close,
  }));
}

describe('chart UI utilities', () => {
  it('ensureChartInterval collapses 60s spacing into 5m buckets', () => {
    const sessionStart = istSessionBucketStart(Math.floor(Date.now() / 1000), 5);
    const minuteBars: ChartBar[] = [];
    for (let i = 0; i < 25; i++) {
      const t = sessionStart + i * 60;
      minuteBars.push({ time: t, open: 100, high: 101, low: 99, close: 100 + i * 0.1 });
    }
    const five = ensureChartInterval(minuteBars, '5minute');
    expect(five.length).toBeLessThan(minuteBars.length);
    expect(five.length).toBeGreaterThanOrEqual(5);
    for (let i = 1; i < five.length; i++) {
      expect(five[i].time - five[i - 1].time).toBe(300);
    }
  });

  it('calculates SMA values at the matching candle timestamps', () => {
    const result = movingAverage(bars([10, 20, 30, 40]), 3, 'sma');
    expect(result).toEqual([
      { time: bars([10, 20, 30, 40])[2].time, value: 20 },
      { time: bars([10, 20, 30, 40])[3].time, value: 30 },
    ]);
  });

  it('computes Bollinger band middle near the SMA', () => {
    const candles = bars([10, 12, 11, 13, 12, 14, 13, 15, 14, 16, 15, 17, 16, 18, 17, 19, 18, 20, 19, 21]);
    const bb = bollingerBands(candles, 20, 2);
    expect(bb.length).toBe(1);
    expect(bb[0].middle).toBeCloseTo(15.5, 1);
    expect(bb[0].upper).toBeGreaterThan(bb[0].middle);
    expect(bb[0].lower).toBeLessThan(bb[0].middle);
  });

  it('extends trend segments across a time window', () => {
    const line = extendTrendSegment(
      { time: 100, value: 10 },
      { time: 200, value: 20 },
      50,
      250,
    );
    expect(line[0].time).toBe(50);
    expect(line[1].time).toBe(250);
    expect(line[0].value).toBeCloseTo(5, 6);
    expect(line[1].value).toBeCloseTo(25, 6);
  });

  it('persists indicator preferences', () => {
    localStorage.clear();
    saveChartIndicatorPrefs(new Set(['ema21', 'bb20']));
    expect([...loadChartIndicatorPrefs()].sort()).toEqual(['bb20', 'ema21']);
  });

  it('seeds EMA with SMA and applies the EMA multiplier', () => {
    const result = movingAverage(bars([10, 20, 40, 50]), 3, 'ema');
    expect(result[0].value).toBeCloseTo(70 / 3, 8);
    expect(result[1].value).toBeCloseTo((50 - 70 / 3) * 0.5 + 70 / 3, 8);
  });

  it('produces RSI between 0 and 100', () => {
    const rsi = relativeStrengthIndex(bars([44, 44.5, 43, 44, 45, 46, 45.5, 46.5, 47, 46, 47.5, 48, 47, 48.5, 49]), 14);
    expect(rsi.length).toBeGreaterThan(0);
    for (const point of rsi) {
      expect(point.value).toBeGreaterThanOrEqual(0);
      expect(point.value).toBeLessThanOrEqual(100);
    }
  });

  it('formats a unix candle time in India Standard Time', () => {
    const time = Date.UTC(2026, 8, 15, 3, 45) / 1000;
    expect(istDateTime(time)).toContain('09:15');
    expect(istDateTime(time)).toContain('15');
  });

  it('clamps absurd intraday wicks', () => {
    const time = Math.floor(Date.parse('2026-10-23T15:10:00+05:30') / 1000);
    const bar = { time, open: 22480, high: 22904, low: 22476, close: 22517 };
    const clamped = clampIntradayBarWicks(bar, '5minute');
    const bodyHigh = Math.max(bar.open, bar.close);
    expect(clamped.high).toBeLessThan(bar.high);
    expect(clamped.high).toBeLessThanOrEqual(bodyHigh + bar.close * 0.007 + 1);
    expect(clamped.close).toBe(22517);
  });

  it('scales bar spacing to fill plot width for a logical span', () => {
    const plot = chartPlotWidthFromHost(1200);
    expect(chartBarSpacingForLogicalSpan(plot, 200)).toBeGreaterThan(6);
    expect(chartBarSpacingForLogicalSpan(plot, 200)).toBeLessThanOrEqual(28);
    expect(chartBarSpacingForLogicalSpan(plot, 200) * 200).toBeGreaterThanOrEqual(plot * 0.95);
  });

  it('compresses overnight gaps for lightweight-charts times', () => {
    const step = 300;
    const day1: ChartBar[] = [
      { time: 1_000, open: 1, high: 2, low: 1, close: 2 },
      { time: 1_000 + step, open: 2, high: 3, low: 2, close: 3 },
    ];
    const day2Start = 1_000 + 86_400;
    const day2: ChartBar[] = [
      { time: day2Start, open: 3, high: 4, low: 3, close: 4 },
      { time: day2Start + step, open: 4, high: 5, low: 4, close: 5 },
    ];
    const { candles, timeMap } = mapIntradayCandlesToLightweightTimes([...day1, ...day2], '5minute');
    expect(candles[2].time - candles[1].time).toBe(step);
    expect(timeMap.lwToUnix.get(candles[2].time)).toBe(day2Start);
  });

  it('returns one session marker per IST trading date', () => {
    const first = bars([1, 2]);
    const secondDay = bars([3], first[0].time + 86400);
    expect(sessionStartBars([...first, ...secondDay]).map((bar) => bar.time)).toEqual([
      first[0].time,
      secondDay[0].time,
    ]);
  });

  it('does not merge candles when price scale changes (symbol switch)', () => {
    const indexBars = bars([22_000, 22_100], 1_700_000_000);
    const stockBars = bars([865, 870], 1_700_000_000);
    const merged = mergeChartCandlesStable(indexBars, stockBars);
    expect(merged).toEqual(stockBars);
  });

  it('dhanFaithful path keeps broker wicks without client clamp', () => {
    const time = Math.floor(Date.parse('2026-10-23T15:10:00+05:30') / 1000);
    const bar = { time, open: 22480, high: 22904, low: 22476, close: 22517 };
    const cleaned = sanitizeChartCandles([bar], '5minute', { dhanFaithful: true });
    expect(cleaned[0].high).toBe(22904);
    expect(cleaned[0].close).toBe(22517);
  });

  it('dhanFaithful path runs with a single bar (no count gate)', () => {
    const time = Math.floor(Date.parse('2023-11-15T10:00:00+05:30') / 1000);
    const bar = { time, open: 1, high: 2, low: 1, close: 1.5 };
    expect(sanitizeChartCandles([bar], 'minute', { dhanFaithful: true }).length).toBe(1);
  });

  it('platformFaithful drops weekend bars from Timescale history', () => {
    const sun = Math.floor(Date.parse('2026-11-08T10:00:00+05:30') / 1000);
    const mon = Math.floor(Date.parse('2026-11-09T10:00:00+05:30') / 1000);
    const bars: ChartBar[] = [
      { time: sun, open: 25_500, high: 25_510, low: 25_490, close: 25_505 },
      { time: mon, open: 25_600, high: 25_610, low: 25_590, close: 25_605 },
    ];
    const cleaned = sanitizeChartCandles(bars, '5minute', { platformFaithful: true });
    expect(cleaned.length).toBe(1);
    expect(cleaned[0].time).toBe(mon);
  });

  it('platformFaithful keeps bars after lastTradedSessionDateKey (demo / closed market)', () => {
    const sessionStart = Math.floor(Date.parse('2026-11-22T09:15:00+05:30') / 1000);
    const bars: ChartBar[] = [];
    for (let i = 0; i < 10; i++) {
      const t = sessionStart + i * 300;
      bars.push({ time: t, open: 25_800, high: 25_805, low: 25_795, close: 25_802 });
    }
    const cleaned = sanitizeChartCandles(bars, '5minute', { platformFaithful: true });
    expect(cleaned.length).toBe(10);
    expect(
      chartSeriesHasInvalidIntradayBars(bars, '5minute', undefined, { platformFaithful: true }),
    ).toBe(false);
    expect(sanitizeChartCandles(bars, '5minute').length).toBe(0);
  });

  it('drops a single poisoned bar in the middle of index history', () => {
    const sessionStart = Math.floor(Date.parse('2026-12-08T09:15:00+05:30') / 1000);
    const ok = (close: number, i: number): ChartBar => ({
      time: sessionStart + i * 300,
      open: close,
      high: close + 5,
      low: close - 5,
      close,
    });
    const series = [0, 1, 2, 3, 4, 5, 6].map((i) => ok(25_800 + i, i));
    series[3] = { time: series[3].time, open: 2_580_000, high: 2_590_000, low: 2_570_000, close: 2_580_000 };
    const cleaned = dropChartScaleOutliers(series);
    expect(cleaned.length).toBe(series.length - 1);
    expect(cleaned.every((b) => b.close < 30_000)).toBeTrue();
  });

  it('drops a tiny mispriced leading segment and keeps live index history', () => {
    const junk = bars([100, 101, 102], 1_700_000_000);
    const liveStart = junk[junk.length - 1].time + 6 * 3600;
    const live = [82_400, 82_450, 82_480].map((close, index) => ({
      time: liveStart + index * 300,
      open: close,
      high: close,
      low: close,
      close,
    }));
    const cleaned = sanitizeChartCandles([...junk, ...live], '5minute');
    expect(cleaned[0].close).toBeGreaterThan(80_000);
    expect(cleaned.length).toBe(live.length);
  });

  it('keeps multi-day history when a short today-only payload arrives', () => {
    const day1 = bars([10, 11, 12], 1_700_000_000);
    const day2Start = day1[day1.length - 1].time + 86400;
    const history = [...day1, ...bars([20, 21], day2Start)];
    const todayOnly = bars([22, 23, 24], day2Start + 3600);
    const merged = mergeChartCandlesStable(history, todayOnly);
    expect(merged.length).toBeGreaterThan(todayOnly.length);
    expect(merged[0].time).toBe(history[0].time);
    expect(merged.at(-1)?.close).toBe(24);
  });

  it('normalizes duplicate timestamps and sorts candles', () => {
    const bars = normalizeChartCandles([
      { time: 200, open: 2, high: 3, low: 1, close: 2 },
      { time: 100, open: 1, high: 2, low: 1, close: 1 },
      { time: 200, open: 2, high: 4, low: 1, close: 3 },
    ]);
    expect(bars.map((bar) => bar.time)).toEqual([100, 200]);
    expect(bars[1].close).toBe(3);
  });

  it('detects tail-only candle updates', () => {
    const previous = bars([10, 20]);
    const tailRevise = bars([10, 21]);
    const append = [...bars([10, 20]), bars([30], previous[1].time + 60)[0]];
    const shifted = bars([11, 21], previous[0].time + 120);
    expect(chartCandlesTailOnlyChange(previous, tailRevise)).toBeTrue();
    expect(chartCandlesTailOnlyChange(previous, append)).toBeTrue();
    expect(chartCandlesTailOnlyChange(previous, shifted)).toBeFalse();
  });

  it('finds the first changed candle without treating an append as a full reset', () => {
    const previous = bars([10, 20]);
    const updated = [...bars([10, 21]), bars([30], previous[1].time + 60)[0]];
    expect(firstChangedCandle(previous, updated)).toBe(1);
    expect(firstChangedCandle(previous, previous)).toBe(previous.length);
  });

  it('prefers chart close when board LTP diverges too far from chart', () => {
  // Index threshold is 3.5%; ~1.2% drift keeps board LTP during session.
    expect(boardDisplayLast(22786, 22517, true, true)).toBe(22786);
    expect(boardDisplayLast(23400, 22517, true, true)).toBe(22517);
    expect(boardDisplayLast(22520, 22517, true, true)).toBe(22520);
    expect(boardDisplayLast(22786, 22517, true, false)).toBe(22517);
    expect(boardDisplayLast(25800.6, 25460, true, false, 'FallbackClose')).toBe(25800.6);
    expect(boardDisplayLast(25667, 25183, true, false, 'VerifiedClose')).toBe(25667);
  });

  it('rescales last session candles to board anchor after close', () => {
    const session = lastTradedSessionDateKey();
    const base = Math.floor(Date.parse(`${session}T04:00:00.000Z`) / 1000);
    const candles = [
      { time: base, open: 25000, high: 25050, low: 24990, close: 25020 },
      { time: base + 300, open: 25020, high: 25030, low: 24980, close: 25183.61 },
    ];
    const scaled = rescaleLastTradedSessionToAnchor(
      candles,
      25667,
      '5minute',
      false,
      'VerifiedClose',
    );
    expect(scaled[1].close).toBeCloseTo(25667, 2);
    expect(scaled[0].close).toBeCloseTo(25020 * (25667 / 25183.61), 0);
  });

  it('round-trips valid drawing storage and rejects malformed data', () => {
    const drawing = { id: 'one', kind: 'hline' as const, color: '#fff', price: 100 };
    expect(parseDrawings(JSON.stringify([drawing]))).toEqual([drawing]);
    expect(parseDrawings('{bad')).toEqual([]);
    expect(drawingStorageKey('nifty', '5minute')).toBe('twb-chart-drawings:NIFTY:5minute');
  });
});
