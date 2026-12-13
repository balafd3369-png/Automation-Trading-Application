import { Injectable } from '@angular/core';
import { ChartResponse } from './board.models';
import { isDhanChartSource, isPlatformChartSource } from './chart-dhan-parity.util';
import { chartSeriesHasInvalidIntradayBars, MCX_COMMODITY_SYMBOLS, sanitizeChartCandles } from './chart-ui.util';

const STORAGE_KEY = 'twb.chart.v2';
const MAX_ENTRIES = 24;
const MAX_BAR_COUNT = 3_000;
const MAX_AGE_MS = 10 * 24 * 60 * 60 * 1000;

interface ChartPersistEntry {
  savedAt: number;
  data: ChartResponse;
}

interface ChartPersistStore {
  entries: Record<string, ChartPersistEntry>;
}

/** Persists chart candles in localStorage so the dashboard can paint instantly after reload. */
@Injectable({ providedIn: 'root' })
export class ChartPersistenceService {
  load(key: string): ChartResponse | null {
    try {
      const entry = this.readStore().entries[key];
      if (!entry?.data?.candles?.length) {
        return null;
      }
      if (Date.now() - entry.savedAt > MAX_AGE_MS) {
        return null;
      }
      const parts = key.split('|');
      const sym = (parts[0] ?? '').trim().toUpperCase();
      const interval = parts[1]?.trim() || '5minute';
      const isMcxCommodity = MCX_COMMODITY_SYMBOLS.has(sym);
      const raw = entry.data;
      const platformFaithful = isPlatformChartSource(raw.chartSource);
      if (chartSeriesHasInvalidIntradayBars(raw.candles, interval, undefined, { platformFaithful })) {
        this.remove(key);
        return null;
      }
      const candles = sanitizeChartCandles(raw.candles, interval, {
        dhanFaithful: isDhanChartSource(raw.chartSource),
        platformFaithful,
        isMcxCommodity,
      });
      if (!candles.length) {
        this.remove(key);
        return null;
      }
      return {
        ...raw,
        candles: [...candles],
      };
    } catch {
      return null;
    }
  }

  save(key: string, data: ChartResponse): void {
    if (!data.candles?.length) {
      return;
    }
    try {
      const saveParts = key.split('|');
      const saveSym = (saveParts[0] ?? '').trim().toUpperCase();
      const interval = saveParts[1]?.trim() || '5minute';
      const isMcxCommodityOnSave = MCX_COMMODITY_SYMBOLS.has(saveSym);
      const sanitized = sanitizeChartCandles(data.candles, interval, {
        dhanFaithful: isDhanChartSource(data.chartSource),
        platformFaithful: isPlatformChartSource(data.chartSource),
        isMcxCommodity: isMcxCommodityOnSave,
      });
      if (!sanitized.length) {
        return;
      }
      const store = this.readStore();
      const candles =
        sanitized.length > MAX_BAR_COUNT
          ? sanitized.slice(sanitized.length - MAX_BAR_COUNT)
          : sanitized;
      store.entries[key] = {
        savedAt: Date.now(),
        data: { ...data, candles: [...candles] },
      };
      const keys = Object.keys(store.entries);
      if (keys.length > MAX_ENTRIES) {
        keys
          .sort((a, b) => store.entries[a].savedAt - store.entries[b].savedAt)
          .slice(0, keys.length - MAX_ENTRIES)
          .forEach((stale) => delete store.entries[stale]);
      }
      localStorage.setItem(STORAGE_KEY, JSON.stringify(store));
    } catch {
      // Quota or private mode — in-memory cache still helps for the session.
    }
  }

  remove(key: string): void {
    try {
      const store = this.readStore();
      if (store.entries[key]) {
        delete store.entries[key];
        localStorage.setItem(STORAGE_KEY, JSON.stringify(store));
      }
    } catch {
      // ignore
    }
  }

  private readStore(): ChartPersistStore {
    const raw = localStorage.getItem(STORAGE_KEY);
    if (!raw) {
      return { entries: {} };
    }
    const parsed = JSON.parse(raw) as ChartPersistStore;
    if (!parsed?.entries || typeof parsed.entries !== 'object') {
      return { entries: {} };
    }
    return parsed;
  }
}
