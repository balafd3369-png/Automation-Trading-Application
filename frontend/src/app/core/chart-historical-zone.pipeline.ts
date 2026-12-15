import {
  ChartBar,
  ChartResponse,
  HistoricalZoneResponse,
  SymbolSnapshot,
} from './board.models';
import { istParts } from './chart-ui.util';
import { symbolHasVerifiedZones } from './trading-ui.util';

export type ChartZoneLevels = Pick<ChartResponse, 'b2' | 'b1' | 's' | 's1' | 's2'>;

const NO_ZONES: ChartZoneLevels = { b2: 0, b1: 0, s: 0, s1: 0, s2: 0 };

export function isHistoricalZoneResponseCurrent(
  currentTradeDate: string,
  currentSymbol: string,
  requestedTradeDate: string,
  requestedSymbol: string,
): boolean {
  return currentTradeDate === requestedTradeDate && currentSymbol === requestedSymbol;
}

/** Single chart-display policy for choosing historical versus verified live zone lines. */
export function resolveChartZoneLevels(
  data: ChartResponse,
  boardRow: SymbolSnapshot | null | undefined,
  selectedTradeDate: string,
  historical: HistoricalZoneResponse | undefined,
): ChartZoneLevels {
  if (
    selectedTradeDate &&
    historical?.name === data.name &&
    historical.tradeDate === selectedTradeDate &&
    historicalSessionLogicalRange(data.candles, selectedTradeDate) !== null
  ) {
    return historical;
  }
  if (!boardRow || !symbolHasVerifiedZones(boardRow)) {
    return NO_ZONES;
  }
  if (boardRow.b1 > 0 && boardRow.b2 > 0 && boardRow.s1 > 0 && boardRow.s2 > 0) {
    return boardRow;
  }
  if (data.b1 > 0 && data.b2 > 0 && data.s1 > 0 && data.s2 > 0) {
    return data;
  }
  return NO_ZONES;
}

/** Logical range for one selected IST session; null keeps the existing viewport unchanged. */
export function historicalSessionLogicalRange(
  candles: ChartBar[],
  tradeDate: string,
  padding = 3,
): { from: number; to: number } | null {
  const indices = candles
    .map((bar, index) => ({ index, date: istParts(bar.time).dateKey }))
    .filter((entry) => entry.date === tradeDate)
    .map((entry) => entry.index);
  if (!indices.length) {
    return null;
  }
  return {
    from: Math.max(0, indices[0] - padding),
    to: Math.min(candles.length - 1, indices.at(-1)! + padding),
  };
}
