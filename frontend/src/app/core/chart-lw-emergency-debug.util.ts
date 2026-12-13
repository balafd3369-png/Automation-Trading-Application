import { ChartBar } from './board.models';
import { istDateTime, istParts, istWeekday } from './chart-ui.util';

export type LwCandlePoint = {
  time: number;
  open: number;
  high: number;
  low: number;
  close: number;
};

/** Tag every batch that can reach Lightweight Charts setData/update. */
export type ChartCandleIngressSource =
  | 'API_RESPONSE'
  | 'LOCAL_STORAGE'
  | 'CHART_CACHE'
  | 'IN_MEMORY_CACHE'
  | 'SIGNALR'
  | 'MARKET_CHART'
  | 'CHART_HUB'
  | 'SYNC_LIVE_CANDLE'
  | 'ROLL_FORMING_BAR'
  | 'PATCH_FORMING_BAR'
  | 'MERGE_CHART_PAYLOAD'
  | 'UNKNOWN';

export type ChartIngressSnapshot = {
  timestampUtc: string;
  label: string;
  source: ChartCandleIngressSource;
  file: string;
  method: string;
  totalBars: number;
  weekendBarsCount: number;
  firstWeekendIndex: number | null;
  firstWeekendBar: EmergencyBarRow | null;
  stack: string;
};

export type EmergencyBarRow = {
  time: number;
  timeIst: string;
  istDateKey: string;
  weekdayIst: string;
  dayOfWeek: string;
  saturday: boolean;
  sunday: boolean;
  open: number;
  high: number;
  low: number;
  close: number;
};

export type ChartLwSetDataTrace = {
  kind: 'setData' | 'update';
  timestampUtc: string;
  source: ChartCandleIngressSource;
  caller: string;
  file: string;
  method: string;
  totalBars: number;
  weekendBarsCount: number;
  firstBar: EmergencyBarRow | null;
  lastBar: EmergencyBarRow | null;
  last20Bars: EmergencyBarRow[];
  stack: string;
};

const ingressLog: ChartIngressSnapshot[] = [];
const MAX_INGRESS = 120;
let lastSetDataTrace: ChartLwSetDataTrace | null = null;
let lastUpdateTrace: ChartLwSetDataTrace | null = null;

const WEEKDAY_SHORT = ['Sun', 'Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat'];

function weekdayIst(timeSec: number): string {
  return WEEKDAY_SHORT[istWeekday(timeSec)];
}

export function isWeekendBarTime(timeSec: number): { saturday: boolean; sunday: boolean } {
  const w = istWeekday(timeSec);
  return { saturday: w === 6, sunday: w === 0 };
}

export function toEmergencyBarRow(bar: Pick<ChartBar, 'time' | 'open' | 'high' | 'low' | 'close'>): EmergencyBarRow {
  const { saturday, sunday } = isWeekendBarTime(bar.time);
  const parts = istParts(bar.time);
  const dayOfWeek = weekdayIst(bar.time);
  return {
    time: bar.time,
    timeIst: istDateTime(bar.time, true),
    istDateKey: parts.dateKey,
    weekdayIst: dayOfWeek,
    dayOfWeek,
    saturday,
    sunday,
    open: Number(bar.open),
    high: Number(bar.high),
    low: Number(bar.low),
    close: Number(bar.close),
  };
}

export function weekendBarsInSeries(
  candles: ReadonlyArray<Pick<ChartBar, 'time' | 'open' | 'high' | 'low' | 'close'>>,
): { count: number; firstIndex: number | null; first: EmergencyBarRow | null } {
  let count = 0;
  let firstIndex: number | null = null;
  let first: EmergencyBarRow | null = null;
  for (let i = 0; i < candles.length; i++) {
    const { saturday, sunday } = isWeekendBarTime(candles[i].time);
    if (saturday || sunday) {
      count++;
      if (firstIndex === null) {
        firstIndex = i;
        first = toEmergencyBarRow(candles[i]);
      }
    }
  }
  return { count, firstIndex, first };
}

function captureStack(skipFrames = 2): string {
  const err = new Error();
  const lines = (err.stack ?? '').split('\n').slice(skipFrames);
  return lines.join('\n');
}

function parseCaller(stack: string): { file: string; method: string } {
  const line = stack.split('\n')[0]?.trim() ?? '';
  const m = line.match(/at\s+(?:(.+?)\s+\()?(.+?):\d+:\d+/);
  return {
    method: m?.[1]?.trim() || 'unknown',
    file: m?.[2]?.trim() || 'unknown',
  };
}

export function inferIngressSourceFromLabel(label: string): ChartCandleIngressSource {
  if (label.includes('httpResponse') || label.includes('httpRaw')) {
    return 'API_RESPONSE';
  }
  if (label.includes('fallbackChart')) {
    return 'UNKNOWN';
  }
  if (label.includes('applyChartLiveUpdate')) {
    return 'MARKET_CHART';
  }
  if (label.includes('rollFormingBarOnClock')) {
    return 'ROLL_FORMING_BAR';
  }
  if (label.includes('paintSyncedLiveCandle') || label.includes('syncLiveChart')) {
    return 'SYNC_LIVE_CANDLE';
  }
  if (label.includes('merge') || label.includes('afterResolve')) {
    return 'MERGE_CHART_PAYLOAD';
  }
  if (label.includes('localStorage')) {
    return 'LOCAL_STORAGE';
  }
  if (label.includes('memoryCache')) {
    return 'IN_MEMORY_CACHE';
  }
  return 'UNKNOWN';
}

/** Snapshot candles at a pipeline stage (API, resolve, live, etc.). */
export function snapshotChartIngress(
  label: string,
  candles: ReadonlyArray<ChartBar>,
  source?: ChartCandleIngressSource,
): void {
  const stack = captureStack(3);
  const { file, method } = parseCaller(stack);
  const weekend = weekendBarsInSeries(candles);
  const src = source ?? inferIngressSourceFromLabel(label);
  const snap: ChartIngressSnapshot = {
    timestampUtc: new Date().toISOString(),
    label,
    source: src,
    file,
    method,
    totalBars: candles.length,
    weekendBarsCount: weekend.count,
    firstWeekendIndex: weekend.firstIndex,
    firstWeekendBar: weekend.first,
    stack,
  };
  ingressLog.push(snap);
  if (ingressLog.length > MAX_INGRESS) {
    ingressLog.shift();
  }
  if (weekend.count > 0) {
    console.error('[CHART-WEEKEND-INGRESS]', {
      label,
      source: src,
      file,
      method,
      weekendBarsCount: weekend.count,
      firstWeekendBar: weekend.first,
      stack,
    });
  }
}

export function buildEmergencyLwPayload(
  candles: LwCandlePoint[],
): {
  totalBars: number;
  firstBar: EmergencyBarRow | null;
  lastBar: EmergencyBarRow | null;
  last20Bars: EmergencyBarRow[];
  weekendBarsCount: number;
} {
  const weekendBarsCount = weekendBarsInSeries(candles).count;
  const last20Bars = candles.slice(Math.max(0, candles.length - 20)).map((c) => toEmergencyBarRow(c));
  return {
    totalBars: candles.length,
    firstBar: candles.length ? toEmergencyBarRow(candles[0]) : null,
    lastBar: last20Bars[last20Bars.length - 1] ?? null,
    last20Bars,
    weekendBarsCount,
  };
}

function traceFirstWeekendIngress(): ChartIngressSnapshot | null {
  for (const snap of ingressLog) {
    if (snap.weekendBarsCount > 0) {
      return snap;
    }
  }
  return null;
}

function printBarTable(rows: EmergencyBarRow[]): void {
  console.table(
    rows.map((r) => ({
      timestamp: r.time,
      ist: r.timeIst,
      dayOfWeek: r.dayOfWeek,
      open: r.open,
      high: r.high,
      low: r.low,
      close: r.close,
    })),
  );
}

export function emergencyLogBeforeLwSetData(
  candles: LwCandlePoint[],
  caller: string,
  source: ChartCandleIngressSource,
): void {
  const stack = captureStack(2);
  const { file, method } = parseCaller(stack);
  const payload = buildEmergencyLwPayload(candles);
  const trace: ChartLwSetDataTrace = {
    kind: 'setData',
    timestampUtc: new Date().toISOString(),
    source,
    caller,
    file,
    method,
    totalBars: payload.totalBars,
    weekendBarsCount: payload.weekendBarsCount,
    firstBar: payload.firstBar,
    lastBar: payload.lastBar,
    last20Bars: payload.last20Bars,
    stack,
  };
  lastSetDataTrace = trace;
  console.error('[CHART-LW-DATA] setData', {
    SOURCE: source,
    caller,
    file,
    method,
    BAR_COUNT: payload.totalBars,
    FIRST_BAR: payload.firstBar,
    LAST_BAR: payload.lastBar,
    WEEKEND_BARS: payload.weekendBarsCount,
    stack,
  });
  printBarTable(payload.last20Bars);
  if (payload.weekendBarsCount > 0) {
    const origin = traceFirstWeekendIngress();
    console.error('[CHART-WEEKEND-TRACE] setData', {
      FILE: origin?.file ?? file,
      METHOD: origin?.method ?? method,
      LABEL: origin?.label ?? 'not captured (refresh after deploy)',
      SOURCE: origin?.source ?? source,
      firstWeekendBar: origin?.firstWeekendBar ?? payload.firstBar,
      stack: origin?.stack ?? stack,
    });
  }
}

export function emergencyLogBeforeLwUpdate(
  bar: LwCandlePoint,
  caller: string,
  source: ChartCandleIngressSource,
): void {
  const stack = captureStack(2);
  const { file, method } = parseCaller(stack);
  const row = toEmergencyBarRow(bar);
  const weekendBarsCount = row.saturday || row.sunday ? 1 : 0;
  const trace: ChartLwSetDataTrace = {
    kind: 'update',
    timestampUtc: new Date().toISOString(),
    source,
    caller,
    file,
    method,
    totalBars: 1,
    weekendBarsCount,
    firstBar: row,
    lastBar: row,
    last20Bars: [row],
    stack,
  };
  lastUpdateTrace = trace;
  console.error('[CHART-LW-DATA] update', {
    SOURCE: source,
    caller,
    file,
    method,
    BAR_COUNT: 1,
    BAR: row,
    WEEKEND: weekendBarsCount > 0,
    stack,
  });
  printBarTable([row]);
  if (weekendBarsCount > 0) {
    const origin = traceFirstWeekendIngress();
    console.error('[CHART-WEEKEND-TRACE] update', {
      FILE: origin?.file ?? file,
      METHOD: origin?.method ?? method,
      LABEL: origin?.label ?? 'not captured',
      SOURCE: origin?.source ?? source,
      bar: row,
      stack: origin?.stack ?? stack,
    });
  }
}

/** Expose ingress log for DevTools: `window.__chartIngressLog` */
export function exposeChartIngressDebug(
  win: Window & {
    __chartIngressLog?: ChartIngressSnapshot[];
    __chartLwLastSetData?: ChartLwSetDataTrace | null;
    __chartLwLastUpdate?: ChartLwSetDataTrace | null;
  },
): void {
  win.__chartIngressLog = ingressLog;
  Object.defineProperty(win, '__chartLwLastSetData', {
    get: () => lastSetDataTrace,
    configurable: true,
  });
  Object.defineProperty(win, '__chartLwLastUpdate', {
    get: () => lastUpdateTrace,
    configurable: true,
  });
}