import { ChartBar, ChartSource } from './board.models';

export function isDhanChartSource(source: ChartSource | undefined): boolean {
  return source === 'Dhan';
}

/** Worker + Redis/Timescale path — skip live-market calendar caps on the client. */
export function isPlatformChartSource(source: ChartSource | undefined): boolean {
  return source === 'Platform';
}

/** Dhan mode: sort, dedupe, weekday filter — no OHLC mutation. */
export function prepareDhanChartCandles(candles: ChartBar[]): ChartBar[] {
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

import { isIstCashSessionOpen, isValidIntradayBarTime, logIntradayBarReject } from './chart-ui.util';

/** Reject ticks that would paint a 100× scale glitch on the forming bar (bad merge / board spike). */
export function isChartLivePriceSane(
  liveLast: number,
  reference: number,
  maxDeviation = 0.12,
): boolean {
  if (liveLast <= 0) {
    return false;
  }
  if (reference <= 0) {
    return true;
  }
  return Math.abs(liveLast - reference) / reference <= maxDeviation;
}

export function patchFormingBarFromLtp(
  tail: ChartBar,
  liveLast: number,
): ChartBar {
  if (liveLast <= 0) {
    return tail;
  }
  const reference = tail.close > 0 ? tail.close : tail.open;
  if (!isChartLivePriceSane(liveLast, reference)) {
    return tail;
  }
  const nowSec = Math.floor(Date.now() / 1000);
  if (!isIstCashSessionOpen(nowSec)) {
    return tail;
  }
  if (!isValidIntradayBarTime(tail.time, nowSec)) {
    logIntradayBarReject('patchFormingBarFromLtp', tail.time);
    return tail;
  }
  return {
    time: tail.time,
    open: tail.open,
    high: Math.max(tail.high, liveLast),
    low: Math.min(tail.low > 0 ? tail.low : liveLast, liveLast),
    close: liveLast,
  };
}

export function assertHistoricalBarsUnchanged(before: ChartBar[], after: ChartBar[]): boolean {
  if (before.length !== after.length) {
    return false;
  }
  for (let i = 0; i < before.length - 1; i++) {
    const a = before[i];
    const b = after[i];
    if (
      a.time !== b.time
      || a.open !== b.open
      || a.high !== b.high
      || a.low !== b.low
      || a.close !== b.close
    ) {
      return false;
    }
  }
  return true;
}

export type DhanParityStatus = 'PASS' | 'FAIL';

export interface DhanParityValidation {
  status: DhanParityStatus;
  chartBars: number;
  dhanBars: number;
  chartSource?: string;
  differences?: Array<{
    timeUnix: number;
    kind: string;
    dhan?: number[];
    chart?: number[];
  }>;
}