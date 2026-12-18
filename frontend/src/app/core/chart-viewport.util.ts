/** Persisted Lightweight Charts time-scale viewport (logical range + bar spacing). */

export const CHART_VIEWPORT_STORAGE_KEY = 'twb.chart.viewport.v1';
const MAX_VIEWPORT_ENTRIES = 48;

export type ChartViewportState = {
  from: number;
  to: number;
  barSpacing?: number;
  savedAt: number;
};

type ChartViewportStore = {
  entries: Record<string, ChartViewportState>;
};

export function defaultVisibleBarCount(interval: string, isIndex: boolean): number {
  if (interval === 'day') {
    return 120;
  }
  if (interval === 'minute') {
    return isIndex ? 240 : 180;
  }
  if (interval === '5minute') {
    return isIndex ? 195 : 150;
  }
  if (interval === '15minute') {
    return isIndex ? 165 : 120;
  }
  if (interval === '60minute') {
    return isIndex ? 96 : 72;
  }
  return isIndex ? 165 : 120;
}

/** Clamp a saved/default logical range to the current series length. */
export function clampLogicalRange(
  from: number,
  to: number,
  barCount: number,
  rightPad = 0,
): { from: number; to: number } | null {
  if (!Number.isFinite(from) || !Number.isFinite(to) || barCount <= 0) {
    return null;
  }
  const last = barCount - 1;
  let lo = Math.min(from, to);
  let hi = Math.max(from, to);
  if (hi - lo < 2) {
    hi = lo + 2;
  }
  // If the saved window is entirely past the series (history truncated), reject.
  if (lo > last + 8) {
    return null;
  }
  lo = Math.max(0, Math.min(lo, last));
  hi = Math.max(lo + 2, Math.min(hi, last + Math.max(0, rightPad) + 4));
  return { from: lo, to: hi };
}

export function buildDefaultLogicalRange(
  barCount: number,
  interval: string,
  isIndex: boolean,
  rightPad = 0,
): { from: number; to: number } | null {
  if (barCount <= 0) {
    return null;
  }
  if (barCount <= 6) {
    return { from: 0, to: Math.max(0, barCount - 1) + rightPad };
  }
  const last = barCount - 1;
  const visible = Math.min(barCount, defaultVisibleBarCount(interval, isIndex));
  const from = Math.max(0, last - visible + 1);
  return { from, to: last + rightPad };
}

export function isUsableViewportState(
  state: ChartViewportState | null | undefined,
  barCount: number,
): state is ChartViewportState {
  if (!state || barCount <= 0) {
    return false;
  }
  return clampLogicalRange(state.from, state.to, barCount) != null;
}

function readStore(): ChartViewportStore {
  try {
    const raw = localStorage.getItem(CHART_VIEWPORT_STORAGE_KEY);
    if (!raw) {
      return { entries: {} };
    }
    const parsed = JSON.parse(raw) as ChartViewportStore;
    if (!parsed || typeof parsed !== 'object' || !parsed.entries || typeof parsed.entries !== 'object') {
      return { entries: {} };
    }
    return parsed;
  } catch {
    return { entries: {} };
  }
}

function writeStore(store: ChartViewportStore): void {
  const keys = Object.keys(store.entries);
  if (keys.length > MAX_VIEWPORT_ENTRIES) {
    const ranked = keys
      .map((key) => ({ key, at: store.entries[key]?.savedAt ?? 0 }))
      .sort((a, b) => b.at - a.at)
      .slice(0, MAX_VIEWPORT_ENTRIES);
    const next: Record<string, ChartViewportState> = {};
    for (const row of ranked) {
      const entry = store.entries[row.key];
      if (entry) {
        next[row.key] = entry;
      }
    }
    store.entries = next;
  }
  localStorage.setItem(CHART_VIEWPORT_STORAGE_KEY, JSON.stringify(store));
}

export function loadChartViewport(key: string): ChartViewportState | null {
  if (!key) {
    return null;
  }
  try {
    const entry = readStore().entries[key];
    if (!entry) {
      return null;
    }
    if (
      !Number.isFinite(entry.from)
      || !Number.isFinite(entry.to)
      || entry.to <= entry.from
    ) {
      return null;
    }
    return {
      from: entry.from,
      to: entry.to,
      barSpacing:
        typeof entry.barSpacing === 'number' && entry.barSpacing > 0 ? entry.barSpacing : undefined,
      savedAt: typeof entry.savedAt === 'number' ? entry.savedAt : 0,
    };
  } catch {
    return null;
  }
}

export function saveChartViewport(
  key: string,
  state: Omit<ChartViewportState, 'savedAt'> & { savedAt?: number },
): void {
  if (!key || !Number.isFinite(state.from) || !Number.isFinite(state.to) || state.to <= state.from) {
    return;
  }
  try {
    const store = readStore();
    store.entries[key] = {
      from: state.from,
      to: state.to,
      barSpacing:
        typeof state.barSpacing === 'number' && state.barSpacing > 0 ? state.barSpacing : undefined,
      savedAt: state.savedAt ?? Date.now(),
    };
    writeStore(store);
  } catch {
    /* ignore quota / private mode */
  }
}

export function clearChartViewport(key: string): void {
  if (!key) {
    return;
  }
  try {
    const store = readStore();
    if (!(key in store.entries)) {
      return;
    }
    delete store.entries[key];
    writeStore(store);
  } catch {
    /* ignore */
  }
}
