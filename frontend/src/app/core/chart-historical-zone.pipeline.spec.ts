import { ChartResponse, HistoricalZoneResponse, SymbolSnapshot } from './board.models';
import {
  historicalSessionLogicalRange,
  isHistoricalZoneResponseCurrent,
  resolveChartZoneLevels,
} from './chart-historical-zone.pipeline';

const chart: ChartResponse = {
  name: 'NIFTY',
  candles: [{
    time: Math.floor(Date.UTC(2026, 11, 14, 3, 45) / 1000),
    open: 100, high: 101, low: 99, close: 100,
  }],
  last: 100,
  b2: 102,
  b1: 101,
  s: 100,
  s1: 99,
  s2: 98,
};

const row: SymbolSnapshot = {
  name: 'NIFTY',
  last: 100,
  todayOpen: 100,
  yesterdayHigh: 102,
  yesterdayLow: 98,
  highTwoDaysAgo: 103,
  lowTwoDaysAgo: 97,
  b2: 104,
  b1: 103,
  s: 100,
  s1: 97,
  s2: 96,
  mark: 'RANGE BOUND',
  tightRange: false,
  previousClose: 100,
  zonesVerified: true,
};

const historical: HistoricalZoneResponse = {
  name: 'NIFTY',
  tradeDate: '2026-12-14',
  todayOpen: 25989.15,
  previousTradeDate: '2026-12-11',
  twoDaysAgoTradeDate: '2026-12-10',
  b2: 25981.03,
  b1: 25971.53,
  s: 25830.98,
  s1: 25769.53,
  s2: 25627.18,
  source: 'timescale',
};

describe('historical zone chart pipeline', () => {
  it('uses matching historical zones and restores verified live zones when cleared', () => {
    expect(resolveChartZoneLevels(chart, row, historical.tradeDate, historical).b1).toBe(25971.53);
    expect(resolveChartZoneLevels(chart, row, '', undefined).b1).toBe(103);
  });

  it('does not apply a stale response after the symbol changes', () => {
    const bankChart = { ...chart, name: 'BANKNIFTY' };
    expect(resolveChartZoneLevels(bankChart, { ...row, name: 'BANKNIFTY' }, historical.tradeDate, historical).b1)
      .toBe(103);
    expect(isHistoricalZoneResponseCurrent(
      '2026-12-14', 'BANKNIFTY', '2026-12-14', 'NIFTY',
    )).toBeFalse();
    expect(isHistoricalZoneResponseCurrent(
      '2026-12-11', 'NIFTY', '2026-12-14', 'NIFTY',
    )).toBeFalse();
  });

  it('returns a padded selected-session range and null when candles are absent', () => {
    const ist = (day: number, hour: number, minute: number) =>
      Math.floor(Date.UTC(2026, 11, day, hour - 5, minute - 30) / 1000);
    const candles = [
      { time: ist(11, 15, 25), open: 1, high: 1, low: 1, close: 1 },
      { time: ist(14, 9, 15), open: 2, high: 2, low: 2, close: 2 },
      { time: ist(14, 9, 20), open: 3, high: 3, low: 3, close: 3 },
      { time: ist(15, 9, 15), open: 4, high: 4, low: 4, close: 4 },
    ];
    expect(historicalSessionLogicalRange(candles, '2026-12-14', 0)).toEqual({ from: 1, to: 2 });
    expect(historicalSessionLogicalRange(candles, '2026-12-10')).toBeNull();
  });

  it('keeps option-style charts zone-free when no verified board row exists', () => {
    expect(resolveChartZoneLevels(chart, undefined, '', undefined)).toEqual({
      b2: 0, b1: 0, s: 0, s1: 0, s2: 0,
    });
  });

  it('does not draw historical zones over a chart that lacks the selected session', () => {
    expect(resolveChartZoneLevels({ ...chart, candles: [] }, row, historical.tradeDate, historical).b1)
      .toBe(103);
  });
});
