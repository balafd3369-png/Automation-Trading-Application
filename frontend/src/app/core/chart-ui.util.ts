import { ChartBar } from './board.models';
import { isNseTradingHoliday } from './nse-trading-holidays';

export type IndicatorKind = 'sma20' | 'sma50' | 'ema9' | 'ema21' | 'bb20' | 'rsi14';

export const CHART_INDICATOR_PREFS_KEY = 'twb-chart-indicators';

const INDICATOR_KINDS: IndicatorKind[] = ['sma20', 'sma50', 'ema9', 'ema21', 'bb20', 'rsi14'];

export function loadChartIndicatorPrefs(): Set<IndicatorKind> {
  try {
    const raw = localStorage.getItem(CHART_INDICATOR_PREFS_KEY);
    if (!raw) {
      return new Set<IndicatorKind>(['sma20', 'ema9']);
    }
    const parsed = JSON.parse(raw) as unknown;
    if (!Array.isArray(parsed)) {
      return new Set<IndicatorKind>(['sma20', 'ema9']);
    }
    const kinds = parsed.filter((k): k is IndicatorKind => INDICATOR_KINDS.includes(k as IndicatorKind));
    return kinds.length ? new Set(kinds) : new Set<IndicatorKind>(['sma20', 'ema9']);
  } catch {
    return new Set<IndicatorKind>(['sma20', 'ema9']);
  }
}

export function saveChartIndicatorPrefs(active: Set<IndicatorKind>): void {
  localStorage.setItem(CHART_INDICATOR_PREFS_KEY, JSON.stringify([...active].sort()));
}

export interface ChartDrawing {
  id: string;
  kind: 'hline' | 'trend';
  color: string;
  price?: number;
  from?: { time: number; value: number };
  to?: { time: number; value: number };
}

/** IST has no DST; constructing Intl formatters per bar froze the UI for seconds on 2k+ bar charts. */
const IST_OFFSET_MS = 19_800_000;

const IST_TIME_FORMAT = new Intl.DateTimeFormat('en-IN', {
  timeZone: 'Asia/Kolkata',
  hour12: false,
  hour: '2-digit',
  minute: '2-digit',
});

const IST_DATE_TIME_FORMAT = new Intl.DateTimeFormat('en-IN', {
  timeZone: 'Asia/Kolkata',
  hour12: false,
  hour: '2-digit',
  minute: '2-digit',
  day: '2-digit',
  month: 'short',
  year: 'numeric',
});

const IST_DATE_FORMAT = new Intl.DateTimeFormat('en-IN', {
  timeZone: 'Asia/Kolkata',
  day: '2-digit',
  month: 'short',
});

export function istDateTime(time: number, includeDate = true): string {
  return (includeDate ? IST_DATE_TIME_FORMAT : IST_TIME_FORMAT).format(new Date(time * 1000));
}

export function istDate(time: number): string {
  return IST_DATE_FORMAT.format(new Date(time * 1000));
}

/** Sun=0 … Sat=6 in IST. */
export function istWeekday(timeSec: number): number {
  return new Date(timeSec * 1000 + IST_OFFSET_MS).getUTCDay();
}

export function todayIstDateKey(): string {
  const parts = new Intl.DateTimeFormat('en-CA', {
    timeZone: 'Asia/Kolkata',
    year: 'numeric',
    month: '2-digit',
    day: '2-digit',
  }).formatToParts(new Date());
  const value = (type: Intl.DateTimeFormatPartTypes) => parts.find((p) => p.type === type)?.value ?? '0';
  return `${value('year')}-${value('month')}-${value('day')}`;
}

export function countCandlesOnIstDate(candles: ChartBar[], dateKey: string): number {
  return candles.filter((c) => istParts(c.time).dateKey === dateKey).length;
}

export function istParts(time: number): { dateKey: string; hour: number; minute: number } {
  const d = new Date(time * 1000 + IST_OFFSET_MS);
  const mm = String(d.getUTCMonth() + 1).padStart(2, '0');
  const dd = String(d.getUTCDate()).padStart(2, '0');
  return {
    dateKey: `${d.getUTCFullYear()}-${mm}-${dd}`,
    hour: d.getUTCHours(),
    minute: d.getUTCMinutes(),
  };
}

export function isSessionOpen(time: number): boolean {
  const value = istParts(time);
  return value.hour === 9 && value.minute === 15;
}

/** Weekday in IST (Sat/Sun excluded). */
export function isIstTradingWeekday(timeSec: number): boolean {
  const weekday = istWeekday(timeSec);
  return weekday !== 0 && weekday !== 6;
}

/** Weekday in IST and not an NSE cash holiday. */
export function isIstTradingDay(timeSec: number): boolean {
  if (!isIstTradingWeekday(timeSec)) {
    return false;
  }
  return !isNseTradingHoliday(istParts(timeSec).dateKey);
}

/** NSE cash session: Mon–Fri + 09:15–15:30 IST (holidays filtered server-side on history). */
const MAX_INDEX_BOARD_DEVIATION = 0.035;
const MAX_STOCK_BOARD_DEVIATION = 0.12;

export function isBrokerVerifiedOffHoursQuote(quoteQuality?: string): boolean {
  return (
    quoteQuality === 'VerifiedClose'
    || quoteQuality === 'FallbackClose'
    || quoteQuality === 'VerifiedLive'
  );
}

/**
 * After cash close, rescale the last traded session so candle close matches board/API anchor.
 * Keeps headline, tabs, and chart aligned for m.Stock EOD analysis when broker history drifts.
 */
export function rescaleLastTradedSessionToAnchor(
  candles: ChartBar[],
  anchor: number,
  interval: string,
  sessionOpen: boolean,
  quoteQuality?: string,
): ChartBar[] {
  if (sessionOpen || anchor <= 0 || candles.length === 0 || interval === 'day') {
    return candles;
  }
  if (!isBrokerVerifiedOffHoursQuote(quoteQuality)) {
    return candles;
  }
  const sessionKey = lastTradedSessionDateKey();
  const sessionIndices: number[] = [];
  for (let i = 0; i < candles.length; i++) {
    if (istParts(candles[i].time).dateKey === sessionKey) {
      sessionIndices.push(i);
    }
  }
  if (!sessionIndices.length) {
    return candles;
  }
  const lastClose = candles[sessionIndices[sessionIndices.length - 1]].close;
  if (lastClose <= 0) {
    return candles;
  }
  const deviation = Math.abs(lastClose - anchor) / Math.max(anchor, lastClose);
  if (deviation <= 0.002) {
    return candles;
  }
  const ratio = anchor / lastClose;
  const out = [...candles];
  for (const index of sessionIndices) {
    const bar = candles[index];
    out[index] = {
      ...bar,
      open: bar.open * ratio,
      high: bar.high * ratio,
      low: bar.low * ratio,
      close: bar.close * ratio,
    };
  }
  return out;
}

/** Prefer chart close when board LTP diverges (stale/corrupt broker quote). */
export function boardDisplayLast(
  boardLast: number,
  chartClose: number,
  isIndex: boolean,
  sessionOpen: boolean,
  quoteQuality?: string,
): number | null {
  if (boardLast <= 0 && chartClose <= 0) {
    return null;
  }
  if (!sessionOpen && chartClose > 0) {
    if (isBrokerVerifiedOffHoursQuote(quoteQuality) && boardLast > 0) {
      return boardLast;
    }
    return chartClose;
  }
  if (boardLast <= 0) {
    return chartClose > 0 ? chartClose : null;
  }
  if (chartClose <= 0) {
    return boardLast;
  }
  const anchor = chartClose;
  const deviation = Math.abs(boardLast - anchor) / anchor;
  const max = isIndex ? MAX_INDEX_BOARD_DEVIATION : MAX_STOCK_BOARD_DEVIATION;
  return deviation > max ? chartClose : boardLast;
}

export function isIstCashSessionOpen(timeSec: number): boolean {
  if (!isIstTradingDay(timeSec)) {
    return false;
  }
  const value = istParts(timeSec);
  const minutes = value.hour * 60 + value.minute;
  const open = 9 * 60 + 15;
  const close = 15 * 60 + 30;
  return minutes >= open && minutes < close;
}

/** Latest IST calendar date that may have cash intraday bars (never Sat/Sun). */
let lastTradedMemo: { minute: number; key: string } | null = null;

export function lastTradedSessionDateKey(nowSec = Math.floor(Date.now() / 1000)): string {
  const minute = Math.floor(nowSec / 60);
  if (lastTradedMemo?.minute === minute) {
    return lastTradedMemo.key;
  }
  const key = computeLastTradedSessionDateKey(nowSec);
  lastTradedMemo = { minute, key };
  return key;
}

function computeLastTradedSessionDateKey(nowSec: number): string {
  const p = istParts(nowSec);
  const minutes = p.hour * 60 + p.minute;
  const close = 15 * 60 + 30;
  if (isIstTradingDay(nowSec)) {
    if (isIstCashSessionOpen(nowSec) || minutes >= close) {
      return p.dateKey;
    }
  }
  let d = new Date(`${p.dateKey}T12:00:00+05:30`);
  for (let i = 0; i < 14; i++) {
    d.setDate(d.getDate() - 1);
    const sec = Math.floor(d.getTime() / 1000);
    if (isIstTradingDay(sec)) {
      return istParts(sec).dateKey;
    }
  }
  return p.dateKey;
}

export function isValidIntradayBarTime(timeSec: number, nowSec = Math.floor(Date.now() / 1000)): boolean {
  if (!isIstTradingDay(timeSec)) {
    return false;
  }
  const value = istParts(timeSec);
  const minutes = value.hour * 60 + value.minute;
  if (minutes < 9 * 60 + 15 || minutes >= 15 * 60 + 30) {
    return false;
  }
  if (value.dateKey > lastTradedSessionDateKey(nowSec)) {
    return false;
  }
  return true;
}

export function filterIntradayToAllowedSession(candles: ChartBar[]): ChartBar[] {
  const nowSec = Math.floor(Date.now() / 1000);
  const filtered = candles.filter((c) => isValidIntradayBarTime(c.time, nowSec));
  if (filtered.length < candles.length) {
    const dropped = candles.length - filtered.length;
    console.error(
      `[INTRADAY-BAR-REJECT] Dropped ${dropped} bar(s) outside trading session or after last traded day`,
      {
        lastTraded: lastTradedSessionDateKey(nowSec),
        sampleDropped: candles.find((c) => !isValidIntradayBarTime(c.time, nowSec)),
      },
    );
  }
  return filtered;
}

/** MCX commodity symbols handled by the Platform pipeline. */
export const MCX_COMMODITY_SYMBOLS = new Set(['NATURALGAS']);

/** True when the bar falls within the MCX trading window (09:00–23:30 IST, Mon–Fri). */
export function isValidMcxIntradayBarTime(timeSec: number): boolean {
  if (!isIstTradingDay(timeSec)) {
    return false;
  }
  const { hour, minute } = istParts(timeSec);
  const minutes = hour * 60 + minute;
  // MCX energy window: 09:00–23:30 IST
  return minutes >= 9 * 60 && minutes < 23 * 60 + 30;
}

/** Remove bars outside the MCX trading window from commodity (NATURALGAS etc.) intraday data. */
export function filterIntradayToAllowedMcxSession(candles: ChartBar[]): ChartBar[] {
  const filtered = candles.filter((c) => isValidMcxIntradayBarTime(c.time));
  if (filtered.length < candles.length) {
    console.warn(
      `[MCX-BAR-FILTER] Dropped ${candles.length - filtered.length} bar(s) outside MCX session window`,
    );
  }
  return filtered;
}

export function logIntradayBarReject(source: string, timeSec: number, extra?: Record<string, unknown>): void {
  console.error(`[INTRADAY-BAR-REJECT] ${source}`, {
    timeIst: istDateTime(timeSec, false),
    unix: timeSec,
    lastTraded: lastTradedSessionDateKey(),
    ...extra,
  });
}

export function chartStepMinutes(interval: string): number {
  switch (interval) {
    case 'minute':
      return 1;
    case '5minute':
      return 5;
    case '15minute':
      return 15;
    case '60minute':
      return 60;
    default:
      return 5;
  }
}

/** Snap timestamps to NSE session buckets and merge duplicate buckets (fixes 5m/15m/1h alignment). */
export function alignIntradayBarTimes(candles: ChartBar[], interval: string): ChartBar[] {
  if (interval === 'day' || !candles.length) {
    return candles;
  }
  const step = chartStepMinutes(interval);
  if (step <= 1) {
    return candles;
  }

  const byBucket = new Map<number, ChartBar>();
  for (const bar of candles) {
    const t = istSessionBucketStart(bar.time, step);
    const existing = byBucket.get(t);
    if (!existing) {
      byBucket.set(t, { ...bar, time: t });
      continue;
    }
    byBucket.set(t, {
      time: t,
      open: existing.open,
      high: Math.max(existing.high, bar.high),
      low: Math.min(existing.low, bar.low),
      close: bar.close,
    });
  }
  return [...byBucket.entries()]
    .sort((a, b) => a[0] - b[0])
    .map(([, bar]) => bar);
}

/** Resample when API returns 1m spacing for a higher selected timeframe. */
export function ensureChartInterval(candles: ChartBar[], interval: string): ChartBar[] {
  if (interval === 'day' || interval === 'minute' || candles.length < 3) {
    return alignIntradayBarTimes(candles, interval);
  }
  const step = chartStepMinutes(interval);
  const expected = step * 60;
  const ordered = [...candles].sort((a, b) => a.time - b.time);
  const deltas: number[] = [];
  for (let i = 1; i < Math.min(ordered.length, 40); i++) {
    deltas.push(ordered[i].time - ordered[i - 1].time);
  }
  deltas.sort((a, b) => a - b);
  const median = deltas[Math.floor(deltas.length / 2)] ?? expected;
  if (median < expected * 0.6) {
    return alignIntradayBarTimes(candles, interval);
  }
  return alignIntradayBarTimes(candles, interval);
}

/** Start of the intraday bucket that contains `timeSec` (matches backend BucketStartIst). */
export function istSessionBucketStart(timeSec: number, stepMinutes: number): number {
  const parts = istParts(timeSec);
  const sessionStartMs = Date.parse(`${parts.dateKey}T09:15:00+05:30`);
  const timeMs = timeSec * 1000;
  const minutesFromSession = Math.max(0, Math.floor((timeMs - sessionStartMs) / 60_000));
  const bucketIndex = Math.floor(minutesFromSession / stepMinutes);
  return Math.floor((sessionStartMs + bucketIndex * stepMinutes * 60_000) / 1000);
}

export function sessionStartBars(candles: ChartBar[]): ChartBar[] {
  const sessions: ChartBar[] = [];
  let previousDate = '';
  for (const candle of candles) {
    if (!isValidIntradayBarTime(candle.time)) {
      continue;
    }
    const date = istParts(candle.time).dateKey;
    if (date !== previousDate) {
      sessions.push(candle);
      previousDate = date;
    }
  }
  return sessions;
}

const INTRADAY_INDICATOR_MAX_GAP_SEC = 20 * 60;

/** Drop indicator points that would draw vertical lines across session gaps (LW charts connects all points). */
export function compactIndicatorForIntradayGaps<T extends { time: number; value: number }>(
  points: T[],
  maxGapSec = INTRADAY_INDICATOR_MAX_GAP_SEC,
): T[] {
  if (points.length < 2) {
    return points;
  }
  const out: T[] = [points[0]];
  for (let i = 1; i < points.length; i++) {
    if (points[i].time - points[i - 1].time <= maxGapSec) {
      out.push(points[i]);
    }
  }
  return out;
}

export interface ChartLwTimeMap {
  /** Broker unix seconds → compressed time passed to Lightweight Charts. */
  unixToLw: Map<number, number>;
  /** Lightweight Charts time → broker unix seconds (for tooltips / crosshair). */
  lwToUnix: Map<number, number>;
}

/**
 * Lightweight Charts connects consecutive candle times with lines/bodies across overnight gaps.
 * Re-map multi-session intraday bars onto a contiguous timeline (one bar step per candle).
 */
export function mapIntradayCandlesToLightweightTimes(
  candles: ChartBar[],
  interval: string,
  maxGapSec = INTRADAY_INDICATOR_MAX_GAP_SEC,
): { candles: ChartBar[]; timeMap: ChartLwTimeMap } {
  const emptyMap: ChartLwTimeMap = { unixToLw: new Map(), lwToUnix: new Map() };
  if (interval === 'day' || candles.length === 0) {
    const unixToLw = new Map<number, number>();
    const lwToUnix = new Map<number, number>();
    for (const c of normalizeChartCandles(candles)) {
      unixToLw.set(c.time, c.time);
      lwToUnix.set(c.time, c.time);
    }
    return { candles: normalizeChartCandles(candles), timeMap: { unixToLw, lwToUnix } };
  }
  const step = chartStepMinutes(interval) * 60;
  const sorted = normalizeChartCandles(candles);
  const unixToLw = new Map<number, number>();
  const lwToUnix = new Map<number, number>();
  let lwTime = sorted[0].time;
  unixToLw.set(sorted[0].time, lwTime);
  lwToUnix.set(lwTime, sorted[0].time);
  const out: ChartBar[] = [{ ...sorted[0], time: lwTime }];
  for (let i = 1; i < sorted.length; i++) {
    const prev = sorted[i - 1];
    const cur = sorted[i];
    const gap = cur.time - prev.time;
    if (gap > maxGapSec) {
      lwTime += step;
    } else if (gap > 0) {
      lwTime += gap;
    } else {
      lwTime += step;
    }
    unixToLw.set(cur.time, lwTime);
    lwToUnix.set(lwTime, cur.time);
    out.push({ ...cur, time: lwTime });
  }
  return { candles: out, timeMap: { unixToLw, lwToUnix } };
}

/** Pixels reserved for the right price scale when estimating candle plot width. */
export const CHART_RIGHT_PRICE_SCALE_GUTTER_PX = 78;

/** Plot width for bar-spacing math (host width minus price scale gutter). */
export function chartPlotWidthFromHost(hostWidthPx: number, gutterPx = CHART_RIGHT_PRICE_SCALE_GUTTER_PX): number {
  return Math.max(160, Math.floor(hostWidthPx) - gutterPx - 8);
}

/** Bar spacing so `logicalSpan` candles fill the plot (clamped for readability). */
export function chartBarSpacingForLogicalSpan(
  plotWidthPx: number,
  logicalSpan: number,
  minBarSpacing = 2.5,
  maxBarSpacing = 28,
): number {
  const span = Math.max(1, logicalSpan);
  return Math.min(maxBarSpacing, Math.max(minBarSpacing, plotWidthPx / span));
}

/** Remove trailing broker forward-fill flats on the latest session (hairline duplicate OHLC runs). */
export function stripTrailingIntradayPhantomBars(candles: ChartBar[]): ChartBar[] {
  if (candles.length < 3) {
    return candles;
  }
  const today = todayIstDateKey();
  const lastDate = istParts(candles[candles.length - 1].time).dateKey;
  if (lastDate !== today) {
    return candles;
  }
  let cutIndex = candles.length;
  let phantomRun = 0;
  for (let i = candles.length - 1; i >= 1; i--) {
    const cur = candles[i];
    const prev = candles[i - 1];
    if (istParts(cur.time).dateKey !== lastDate) {
      break;
    }
    const range = cur.high - cur.low;
    const isFlat =
      range <= 0.1
      && Math.abs(cur.open - prev.close) <= 0.1
      && Math.abs(cur.open - cur.close) <= 0.1
      && Math.abs(cur.high - cur.open) <= 0.1
      && Math.abs(cur.low - cur.open) <= 0.1;
    if (isFlat) {
      cutIndex = i;
      phantomRun++;
    } else {
      break;
    }
  }
  if (phantomRun >= 2) {
    return candles.slice(0, cutIndex);
  }
  return candles;
}

export function movingAverage(
  candles: ChartBar[],
  period: number,
  kind: 'sma' | 'ema',
): Array<{ time: number; value: number }> {
  if (period <= 0 || candles.length < period) {
    return [];
  }
  const result: Array<{ time: number; value: number }> = [];
  if (kind === 'sma') {
    let sum = 0;
    for (let i = 0; i < candles.length; i++) {
      sum += candles[i].close;
      if (i >= period) {
        sum -= candles[i - period].close;
      }
      if (i >= period - 1) {
        result.push({ time: candles[i].time, value: sum / period });
      }
    }
    return result;
  }

  let value = candles.slice(0, period).reduce((sum, candle) => sum + candle.close, 0) / period;
  result.push({ time: candles[period - 1].time, value });
  const multiplier = 2 / (period + 1);
  for (let i = period; i < candles.length; i++) {
    value = (candles[i].close - value) * multiplier + value;
    result.push({ time: candles[i].time, value });
  }
  return result;
}

export interface BollingerBandPoint {
  time: number;
  middle: number;
  upper: number;
  lower: number;
}

/** Bollinger bands (SMA ± multiplier × σ) on close — O(n) rolling window. */
export function bollingerBands(
  candles: ChartBar[],
  period = 20,
  multiplier = 2,
): BollingerBandPoint[] {
  if (period <= 1 || candles.length < period) {
    return [];
  }
  const result: BollingerBandPoint[] = [];

  // Welford-style O(n) rolling mean + sum-of-squares.
  // sumX  = Σ close over the window
  // sumX2 = Σ close² over the window
  // variance = (sumX2 / n) - (sumX / n)² = E[X²] - E[X]²
  let sumX = 0;
  let sumX2 = 0;
  for (let i = 0; i < candles.length; i++) {
    const c = candles[i].close;
    sumX += c;
    sumX2 += c * c;
    if (i >= period) {
      const out = candles[i - period].close;
      sumX -= out;
      sumX2 -= out * out;
    }
    if (i >= period - 1) {
      const mean = sumX / period;
      const variance = Math.max(0, sumX2 / period - mean * mean);
      const std = Math.sqrt(variance);
      result.push({
        time: candles[i].time,
        middle: mean,
        upper: mean + multiplier * std,
        lower: mean - multiplier * std,
      });
    }
  }
  return result;
}

/** Wilder RSI on close (0–100). */
export function relativeStrengthIndex(candles: ChartBar[], period = 14): Array<{ time: number; value: number }> {
  if (period <= 0 || candles.length <= period) {
    return [];
  }
  const result: Array<{ time: number; value: number }> = [];
  let avgGain = 0;
  let avgLoss = 0;
  for (let i = 1; i <= period; i++) {
    const change = candles[i].close - candles[i - 1].close;
    if (change >= 0) {
      avgGain += change;
    } else {
      avgLoss -= change;
    }
  }
  avgGain /= period;
  avgLoss /= period;
  const firstRs = avgLoss === 0 ? 100 : avgGain / avgLoss;
  result.push({ time: candles[period].time, value: 100 - 100 / (1 + firstRs) });

  for (let i = period + 1; i < candles.length; i++) {
    const change = candles[i].close - candles[i - 1].close;
    const gain = change > 0 ? change : 0;
    const loss = change < 0 ? -change : 0;
    avgGain = (avgGain * (period - 1) + gain) / period;
    avgLoss = (avgLoss * (period - 1) + loss) / period;
    const rs = avgLoss === 0 ? 100 : avgGain / avgLoss;
    result.push({ time: candles[i].time, value: 100 - 100 / (1 + rs) });
  }
  return result;
}

/** Extend a trend segment across the visible candle time range (ray). */
export function extendTrendSegment(
  from: { time: number; value: number },
  to: { time: number; value: number },
  timeMin: number,
  timeMax: number,
): Array<{ time: number; value: number }> {
  if (timeMin > timeMax) {
    return [];
  }
  if (from.time === to.time) {
    return [{ time: timeMin, value: from.value }, { time: timeMax, value: to.value }];
  }
  const slope = (to.value - from.value) / (to.time - from.time);
  const valueAt = (t: number) => from.value + slope * (t - from.time);
  return [
    { time: timeMin, value: valueAt(timeMin) },
    { time: timeMax, value: valueAt(timeMax) },
  ];
}

export function drawingStorageKey(symbol: string, interval: string): string {
  return `twb-chart-drawings:${symbol.toUpperCase()}:${interval}`;
}

export function parseDrawings(raw: string | null): ChartDrawing[] {
  if (!raw) {
    return [];
  }
  try {
    const value = JSON.parse(raw);
    if (!Array.isArray(value)) {
      return [];
    }
    return value.filter(
      (drawing): drawing is ChartDrawing =>
        drawing
        && typeof drawing.id === 'string'
        && (drawing.kind === 'hline' || drawing.kind === 'trend')
        && typeof drawing.color === 'string',
    );
  } catch {
    return [];
  }
}

/** Remove Sat/Sun intraday bars (phantom candles when the app still receives broker LTP). */
export function filterIntradayToTradingWeekdays(candles: ChartBar[]): ChartBar[] {
  return candles.filter((c) => isIstTradingDay(c.time));
}

/** True when any intraday bar is outside 09:15–15:30 IST, on a holiday/weekend, or after the last traded session. */
export function chartSeriesHasInvalidIntradayBars(
  candles: ChartBar[],
  interval = '5minute',
  nowSec = Math.floor(Date.now() / 1000),
  options?: { platformFaithful?: boolean },
): boolean {
  if (interval === 'day' || !candles.length) {
    return false;
  }

  return candles.some((c) => !isValidIntradayBarTime(c.time, nowSec));
}

/** Clamp corrupt API wicks (matches server ChartBarSanitizer). */
export function clampIntradayBarWicks(bar: ChartBar, interval = '5minute'): ChartBar {
  const open = bar.open > 0 ? bar.open : bar.close;
  const close = bar.close > 0 ? bar.close : open;
  const bodyHigh = Math.max(open, close);
  const bodyLow = Math.min(open, close);
  const mid = (bodyHigh + bodyLow) / 2;
  if (mid <= 0) {
    return bar;
  }
  const maxPct =
    interval === 'minute'
      ? 0.0035
      : interval === '15minute'
        ? 0.01
        : interval === '60minute'
          ? 0.02
          : interval === 'day'
            ? 0.05
            : 0.007;
  const limit = Math.max(mid * maxPct, 2);
  const high = Math.min(bar.high > 0 ? bar.high : bodyHigh, bodyHigh + limit);
  const low = Math.max(bar.low > 0 ? bar.low : bodyLow, bodyLow - limit);
  if (high <= low) {
    return { ...bar, open, close, high: bodyHigh + 0.05, low: bodyLow - 0.05 };
  }
  return { time: bar.time, open, high, low, close };
}

/** Drop a stray earlier timestamp island (wrong token/cache) so history stays one continuous segment. */
export function keepLargestContiguousChartSegment(
  candles: ChartBar[],
  maxGapSec = 4 * 24 * 60 * 60,
): ChartBar[] {
  if (candles.length < 2) {
    return candles;
  }
  const sorted = normalizeChartCandles(candles);
  const segments: ChartBar[][] = [];
  let current: ChartBar[] = [sorted[0]];
  for (let i = 1; i < sorted.length; i++) {
    const gap = sorted[i].time - sorted[i - 1].time;
    if (gap > maxGapSec) {
      segments.push(current);
      current = [sorted[i]];
    } else {
      current.push(sorted[i]);
    }
  }
  segments.push(current);
  const tailClose = sorted[sorted.length - 1]?.close ?? 0;
  const segmentScore = (seg: ChartBar[]) => {
    const len = seg.length;
    const med =
      [...seg].map((c) => c.close).sort((a, b) => a - b)[Math.floor(seg.length / 2)] ?? 0;
    const scale =
      tailClose > 0 && med > 0 ? 1 - Math.min(1, Math.abs(med - tailClose) / tailClose) : 0;
    return len * 1_000_000 + scale * 10_000;
  };
  return segments.reduce((best, seg) => (segmentScore(seg) > segmentScore(best) ? seg : best), segments[0]);
}

/** Drop any bar whose OHLC is on a wildly wrong scale vs the series median (poisoned cache / bad merge). */
export function dropChartScaleOutliers(candles: ChartBar[], maxDeviation = 0.24): ChartBar[] {
  const sorted = normalizeChartCandles(candles);
  if (sorted.length < 5) {
    return sorted;
  }
  const closes = sorted.map((c) => c.close).sort((a, b) => a - b);
  const median = closes[Math.floor(closes.length / 2)] ?? 0;
  if (median <= 0) {
    return sorted;
  }
  const hi = median * (1 + maxDeviation);
  const lo = median * (1 - maxDeviation);
  return sorted.filter(
    (c) =>
      c.open >= lo
      && c.open <= hi
      && c.close >= lo
      && c.close <= hi
      && c.high >= lo
      && c.high <= hi
      && c.low >= lo
      && c.low <= hi,
  );
}

/** Remove leading bars on a wrong scale (e.g. demo 100 vs index 82k) so MAs do not spike. */
export function dropLeadingMispricedBars(candles: ChartBar[], maxDeviation = 0.14): ChartBar[] {
  if (candles.length < 4) {
    return candles;
  }
  const tail = candles.slice(-Math.min(24, candles.length));
  const anchor = Math.max(...tail.map((c) => c.close));
  if (anchor <= 0) {
    return candles;
  }
  const minKeep = Math.min(3, candles.length);
  let start = 0;
  while (start < candles.length - minKeep) {
    const c = candles[start].close;
    if (Math.abs(c - anchor) / anchor <= maxDeviation) {
      break;
    }
    start++;
  }
  return start > 0 ? candles.slice(start) : candles;
}

/**
 * Option premiums routinely move ±50% in a session, so scale-outlier, mispriced-leading and
 * wick-clamp filters (tuned for index/equity) would delete or flatten real candles.
 * Keep broker OHLC as-is; only enforce bucket alignment and the 09:15–15:30 IST session.
 */
export function sanitizeOptionChartCandles(candles: ChartBar[], interval = '5minute'): ChartBar[] {
  const base = normalizeChartCandles(candles);
  if (interval === 'day') {
    return base;
  }
  return filterIntradayToAllowedSession(
    filterIntradayToTradingWeekdays(normalizeChartCandles(ensureChartInterval(base, interval))),
  );
}

/** Calendar filter + OHLC normalize + wick clamp (no live LTP on closed sessions). */
/** Index multi-day intraday: keep all sessions; only strip bad leading scale when many bars present. */
export function sanitizeChartCandles(
  candles: ChartBar[],
  interval = '5minute',
  options?: { dhanFaithful?: boolean; platformFaithful?: boolean; isMcxCommodity?: boolean },
): ChartBar[] {
  if (options?.dhanFaithful) {
    let base = candles
      .filter((c) => c.open > 0 && c.high >= c.low && Number.isFinite(c.time))
      .sort((a, b) => a.time - b.time);
    if (interval !== 'day') {
      base = filterIntradayToAllowedSession(base);
      base = stripTrailingIntradayPhantomBars(base);
      base = dropChartScaleOutliers(base);
    }
    return base;
  }
  if (options?.platformFaithful) {
    let base = normalizeChartCandles(candles);
    if (interval === 'day') {
      return base;
    }
    base = ensureChartInterval(base, interval);
    base = filterIntradayToTradingWeekdays(base);
    // Use MCX session window for commodity symbols, NSE window for all others
    if (options?.isMcxCommodity) {
      base = filterIntradayToAllowedMcxSession(base);
    } else {
      base = filterIntradayToAllowedSession(base);
    }
    return dropChartScaleOutliers(
      base
        .map((bar) => clampIntradayBarWicks(bar, interval))
        .filter((c) => c.open > 0 && c.high >= c.low),
    );
  }
  let base = normalizeChartCandles(candles);
  const multiSession = interval !== 'day' && sessionStartBars(base).length > 1;
  if (interval !== 'day' && base.length >= 4) {
    if (!multiSession || base.length < 80) {
      base = keepLargestContiguousChartSegment(base);
    }
    base = dropLeadingMispricedBars(base);
  }
  const intervalAligned = interval === 'day' ? base : ensureChartInterval(base, interval);
  let normalized = filterIntradayToTradingWeekdays(normalizeChartCandles(intervalAligned)).map((bar) =>
    clampIntradayBarWicks(bar, interval),
  );
  if (interval !== 'day' && normalized.length >= 2) {
    normalized = dropLeadingMispricedBars(normalized);
  }
  if (interval !== 'day') {
    normalized = filterIntradayToAllowedSession(normalized);
    normalized = stripTrailingIntradayPhantomBars(normalized);
    normalized = dropChartScaleOutliers(normalized);
  }
  return normalized;
}

/** Sort ascending, drop invalid OHLC, collapse duplicate timestamps (keep last). */
export function normalizeChartCandles(candles: ChartBar[]): ChartBar[] {
  const sorted = candles
    .filter((c) => c.open > 0 && c.high >= c.low && Number.isFinite(c.time))
    .sort((a, b) => a.time - b.time);
  const out: ChartBar[] = [];
  for (const candle of sorted) {
    const last = out.at(-1);
    if (last && last.time === candle.time) {
      out[out.length - 1] = candle;
    } else {
      out.push(candle);
    }
  }
  return out;
}

/**
 * Combine chart API payloads without letting a short "today only" response erase multi-day history.
 * Per-timestamp OHLC from `incoming` wins.
 */
function chartBarsSharePriceScale(cached: ChartBar[], incoming: ChartBar[]): boolean {
  const prevClose = cached.at(-1)?.close ?? 0;
  const nextClose = incoming[0]?.close ?? 0;
  if (prevClose <= 0 || nextClose <= 0) {
    return true;
  }
  const ratio = prevClose / nextClose;
  return ratio >= 0.25 && ratio <= 4;
}

export function mergeChartCandlesStable(
  cached: ChartBar[],
  incoming: ChartBar[],
  options?: { dhanReplaceOnly?: boolean },
): ChartBar[] {
  const next = normalizeChartCandles(incoming);
  if (options?.dhanReplaceOnly) {
    return next;
  }
  if (!cached.length) {
    return next;
  }
  const prev = normalizeChartCandles(cached);
  if (!next.length) {
    return prev;
  }
  if (!chartBarsSharePriceScale(prev, next)) {
    return next;
  }
  if (next.length >= Math.max(48, Math.floor(prev.length * 0.85)) && next[0].time <= prev[0].time) {
    return next;
  }
  if (next.length >= prev.length && next[0].time <= prev[0].time) {
    return next;
  }
  const byTime = new Map<number, ChartBar>();
  for (const bar of prev) {
    byTime.set(bar.time, bar);
  }
  for (const bar of next) {
    byTime.set(bar.time, bar);
  }
  return dropChartScaleOutliers(normalizeChartCandles([...byTime.values()]));
}

/** Log pipeline step when localStorage `twb-chart-debug` = 1 or URL contains chartDebug=1. */
export function logChartDatasetPipelineStep(step: string, candles: ChartBar[]): void {
  if (typeof window === 'undefined') {
    return;
  }
  const params = new URLSearchParams(window.location.search);
  const enabled =
    params.get('chartDebug') === '1' ||
    (typeof localStorage !== 'undefined' && localStorage.getItem('twb-chart-debug') === '1');
  if (!enabled) {
    return;
  }
  const sorted = normalizeChartCandles(candles);
  console.info('[CHART-DEBUG-TRACE]', {
    step,
    timestamp: new Date().toISOString(),
    barCount: sorted.length,
    firstCandle: sorted[0] ?? null,
    lastCandle: sorted.at(-1) ?? null,
  });
}

/** True when `next` only extends or revises the tail of `previous` (same prefix times). */
export function chartCandlesTailOnlyChange(previous: ChartBar[], next: ChartBar[]): boolean {
  if (!previous.length || next.length < previous.length || next.length > previous.length + 1) {
    return false;
  }
  for (let i = 0; i < previous.length - 1; i++) {
    if (previous[i].time !== next[i].time) {
      return false;
    }
  }
  if (next.length === previous.length) {
    for (let i = 0; i < previous.length; i++) {
      if (previous[i].time !== next[i].time) {
        return false;
      }
    }
    return true;
  }
  for (let i = 0; i < previous.length; i++) {
    if (previous[i].time !== next[i].time) {
      return false;
    }
  }
  return next[next.length - 1].time > previous[previous.length - 1].time;
}

export function firstChangedCandle(previous: ChartBar[], next: ChartBar[]): number {
  if (previous.length === 0 || next.length < previous.length) {
    return 0;
  }
  for (let i = 0; i < next.length; i++) {
    const old = previous[i];
    const current = next[i];
    if (
      !old
      || old.time !== current.time
      || old.open !== current.open
      || old.high !== current.high
      || old.low !== current.low
      || old.close !== current.close
    ) {
      return i;
    }
  }
  return next.length;
}
