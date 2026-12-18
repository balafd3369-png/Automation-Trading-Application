import {
  CHART_VIEWPORT_STORAGE_KEY,
  buildDefaultLogicalRange,
  clearChartViewport,
  clampLogicalRange,
  defaultVisibleBarCount,
  isUsableViewportState,
  loadChartViewport,
  saveChartViewport,
} from './chart-viewport.util';

describe('chart viewport utilities', () => {
  beforeEach(() => {
    localStorage.removeItem(CHART_VIEWPORT_STORAGE_KEY);
  });

  it('defaultVisibleBarCount prefers wider windows for indices', () => {
    expect(defaultVisibleBarCount('5minute', true)).toBeGreaterThan(
      defaultVisibleBarCount('5minute', false),
    );
    expect(defaultVisibleBarCount('minute', true)).toBe(240);
  });

  it('buildDefaultLogicalRange anchors to the right edge', () => {
    const range = buildDefaultLogicalRange(400, '5minute', true, 2);
    expect(range).toEqual({ from: 400 - 195, to: 399 + 2 });
  });

  it('clampLogicalRange rejects ranges past truncated history', () => {
    expect(clampLogicalRange(900, 950, 100)).toBeNull();
    expect(clampLogicalRange(80, 120, 100, 2)).toEqual({ from: 80, to: 105 });
  });

  it('isUsableViewportState requires a clampable window', () => {
    expect(isUsableViewportState({ from: 10, to: 40, savedAt: 1 }, 50)).toBe(true);
    expect(isUsableViewportState({ from: 200, to: 240, savedAt: 1 }, 50)).toBe(false);
    expect(isUsableViewportState(null, 50)).toBe(false);
  });

  it('save and load round-trip through localStorage', () => {
    saveChartViewport('NIFTY|spot|5minute', { from: 12, to: 80, barSpacing: 7 });
    const loaded = loadChartViewport('NIFTY|spot|5minute');
    expect(loaded).toEqual(
      jasmine.objectContaining({ from: 12, to: 80, barSpacing: 7 }),
    );
    clearChartViewport('NIFTY|spot|5minute');
    expect(loadChartViewport('NIFTY|spot|5minute')).toBeNull();
  });

  it('caps stored entries by recency', () => {
    for (let i = 0; i < 55; i++) {
      saveChartViewport(`SYM${i}|spot|5minute`, {
        from: 0,
        to: 10,
        savedAt: 1_000 + i,
      });
    }
    const raw = JSON.parse(localStorage.getItem(CHART_VIEWPORT_STORAGE_KEY) ?? '{}') as {
      entries: Record<string, unknown>;
    };
    expect(Object.keys(raw.entries).length).toBeLessThanOrEqual(48);
    expect(loadChartViewport('SYM54|spot|5minute')).not.toBeNull();
    expect(loadChartViewport('SYM0|spot|5minute')).toBeNull();
  });
});
