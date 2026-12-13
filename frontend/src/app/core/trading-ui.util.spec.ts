import { SymbolSnapshot } from './board.models';
import { istSessionBucketStart } from './chart-ui.util';
import { PaperTradeHistoryItem } from './board.models';
import { LiveExecutionSnapshot } from './board.models';
import {
  brokerConnectedFromFeed,
  brokerLoginRejectedMessage,
  brokerOtpSendSucceeded,
  buildPaperHistoryTrackTotals,
  filterExecutedPaperHistoryTrades,
  paperTradeCapitalUsed,
  preserveBrokerOtpEntry,
  shouldReplaceLiveAgent,
  syncLiveCandle,
  symbolHasVerifiedQuote,
  boardSymbolDisplayLast,
  symbolBoardPriceReady,
  symbolPressureRailEligible,
  pressureRailDisplayLast,
  isCatalogPlaceholderPrice,
  tone,
  inrMagnitudeInIndianWords,
  inrProfitLossInIndianWords,
} from './trading-ui.util';

describe('trading-ui.util', () => {
  const row: SymbolSnapshot = {
    name: 'NIFTY',
    last: 23336.2,
    todayOpen: 23576.15,
    yesterdayHigh: 23600,
    yesterdayLow: 23200,
    highTwoDaysAgo: 23700,
    lowTwoDaysAgo: 23100,
    b2: 23650,
    b1: 23588.08,
    s: 23458.72,
    s1: 23388.08,
    s2: 23150,
    mark: 'SELLING',
    tightRange: false,
    previousClose: 23576.15,
  };

  it('accepts OTP send when API status or message indicates delivery', () => {
    expect(brokerOtpSendSucceeded({ status: 'success' })).toBeTrue();
    expect(brokerOtpSendSucceeded({ status: 'error', message: 'OTP sent to registered mobile' })).toBeTrue();
    expect(brokerOtpSendSucceeded({ status: 'error', message: 'Invalid credentials' })).toBeFalse();
  });

  it('treats invalid username or password as login rejection', () => {
    expect(brokerLoginRejectedMessage('Invalid username or password (3)')).toBeTrue();
    expect(brokerLoginRejectedMessage('m.Stock Type A API key is missing')).toBeTrue();
  });

  it('keeps OTP entry active while board feed says session expired', () => {
    expect(preserveBrokerOtpEntry('session expired — request OTP', true, false)).toBeTrue();
    expect(preserveBrokerOtpEntry('session expired — request OTP', false, false)).toBeFalse();
  });

  it('marks broker connected only for live feeds', () => {
    expect(brokerConnectedFromFeed('m.Stock live')).toBeTrue();
    expect(brokerConnectedFromFeed('m.Stock ltp')).toBeTrue();
    expect(brokerConnectedFromFeed('awaiting broker login')).toBeFalse();
    expect(brokerConnectedFromFeed('mock-1s')).toBeFalse();
  });

  it('syncs last candle close to live board price', () => {
    const nowSec = Math.floor(Date.parse('2026-09-29T10:03:00+05:30') / 1000);
    const bucket = istSessionBucketStart(nowSec, 5);
    const candles = [{ time: bucket, open: 23500, high: 23520, low: 23480, close: 23335.45 }];
    const synced = syncLiveCandle(candles, 23336.2, '5minute', nowSec);
    expect(synced).not.toBeNull();
    expect(synced!.bar.close).toBe(23336.2);
    expect(synced!.bar.high).toBe(23520);
    expect(synced!.bar.low).toBe(23336.2);
    expect(synced!.isNew).toBeFalse();
  });

  it('opens a new 5m bucket when the prior candle is complete', () => {
    const priorBucket = istSessionBucketStart(
      Math.floor(Date.parse('2026-09-29T10:08:00+05:30') / 1000),
      5,
    );
    const nowSec = Math.floor(Date.parse('2026-09-29T10:11:00+05:30') / 1000);
    const candles = [
      { time: priorBucket, open: 23500, high: 23520, low: 23480, close: 23510 },
    ];
    const synced = syncLiveCandle(candles, 23511.5, '5minute', nowSec);
    expect(synced).not.toBeNull();
    expect(synced!.isNew).toBeTrue();
    expect(synced!.bar.time).toBe(istSessionBucketStart(nowSec, 5));
    expect(synced!.bar.open).toBe(23511.5);
  });

  it('does not synthesize a lone intraday bar after the previous session day', () => {
    const lastOct22 = Math.floor(Date.parse('2026-10-22T15:25:00+05:30') / 1000);
    const oct23Morning = Math.floor(Date.parse('2026-10-23T10:05:00+05:30') / 1000);
    const candles = [{ time: lastOct22, open: 22500, high: 22550, low: 22480, close: 22510 }];
    expect(syncLiveCandle(candles, 22492.1, '5minute', oct23Morning)).toBeNull();
  });

  it('does not append overnight candles before the next session open', () => {
    const lastSept29 = Math.floor(Date.parse('2026-09-29T15:25:00+05:30') / 1000);
    const midnightSept30 = Math.floor(Date.parse('2026-09-30T00:15:00+05:30') / 1000);
    const candles = [{ time: lastSept29, open: 25100, high: 25180, low: 25090, close: 25150 }];
    expect(syncLiveCandle(candles, 25180, '5minute', midnightSept30)).toBeNull();
  });

  it('returns flat tone when last equals base', () => {
    const flatRow = { ...row, last: row.todayOpen, previousClose: row.todayOpen };
    expect(tone(flatRow)).toBe('flat');
  });

  it('returns down tone when last is below base', () => {
    expect(tone(row)).toBe('down');
  });

  it('returns up tone when last is above base', () => {
    const upRow = { ...row, last: row.todayOpen + 10 };
    expect(tone(upRow)).toBe('up');
  });

  it('boardSymbolDisplayLast uses previous close instead of placeholder 100', () => {
    expect(
      boardSymbolDisplayLast({
        ...row,
        name: 'MARUTI',
        last: 12450,
        todayOpen: 100,
        yesterdayHigh: 12500,
        yesterdayLow: 12380,
        previousClose: 12450,
        quoteVerified: true,
        quoteQuality: 'VerifiedClose',
      }),
    ).toBe(12450);
  });

  it('symbolHasVerifiedQuote rejects unverified broker rows', () => {
    expect(
      symbolHasVerifiedQuote({
        ...row,
        last: 100,
        quoteVerified: false,
      }),
    ).toBeFalse();
    expect(symbolHasVerifiedQuote({ ...row, last: 612, quoteVerified: true })).toBeTrue();
  });

  it('filterExecutedPaperHistoryTrades drops non-executed statuses', () => {
    const base: PaperTradeHistoryItem = {
      id: 't1',
      underlying: 'NIFTY',
      strategy: 'zone-b1-break-b2',
      direction: 'BULLISH',
      pnl: null,
      openedAt: null,
      closedAt: null,
      createdAt: '2026-10-23T10:00:00+05:30',
      status: 'OPEN',
      maxRisk: 0,
      maxReward: 0,
      exitReason: null,
      legs: [],
    };
    const trades = [
      { ...base, id: 'open', status: 'OPEN' as const },
      { ...base, id: 'closed', status: 'CLOSED' as const, pnl: 100 },
      { ...base, id: 'exp', status: 'EXPIRED' as const },
      { ...base, id: 'rej', status: 'REJECTED' as const },
    ] as PaperTradeHistoryItem[];
    const kept = filterExecutedPaperHistoryTrades(trades);
    expect(kept.map((t) => t.id)).toEqual(['open', 'closed']);
  });

  it('paperTradeCapitalUsed uses backend capitalRequired and qty×entry', () => {
    const trade: PaperTradeHistoryItem = {
      id: 't1',
      status: 'CLOSED',
      strategy: 'bala-10am-high-fade',
      underlying: 'LT',
      direction: 'BEARISH',
      maxRisk: 500,
      maxReward: 1000,
      quantity: 175,
      entryPrice: 4000,
      capitalRequired: 700_000,
      pnl: 35_000,
      exitReason: 'hard stop',
      createdAt: '2026-10-23T11:46:00+05:30',
      openedAt: '2026-10-23T11:46:00+05:30',
      closedAt: '2026-10-23T12:17:00+05:30',
      legs: [
        {
          id: 'l1',
          symbol: 'LT',
          instrumentType: 'STOCK',
          side: 'SELL',
          quantity: 175,
          proposedPrice: 4000,
          entryPrice: 4000,
          currentPrice: null,
          exitPrice: 3800,
          pnl: null,
          strike: null,
          optionRight: null,
          expiry: null,
        },
      ],
    };
    expect(paperTradeCapitalUsed(trade)).toBe(700_000);
  });

  it('allows FallbackClose on rails when zones are verified', () => {
    const stock: SymbolSnapshot = {
      ...row,
      name: 'SBIN',
      last: 818,
      quoteVerified: true,
      quoteQuality: 'FallbackClose',
      zonesVerified: true,
    };
    expect(symbolBoardPriceReady(stock)).toBeTrue();
  });

  it('rejects FallbackClose when zones are not verified', () => {
    const stock: SymbolSnapshot = {
      ...row,
      name: 'SBIN',
      last: 818,
      quoteVerified: true,
      quoteQuality: 'FallbackClose',
      zonesVerified: false,
    };
    expect(symbolBoardPriceReady(stock)).toBeFalse();
  });

  it('detects stuck 100 on low-priced equity when previous close disagrees', () => {
    const stock: SymbolSnapshot = {
      ...row,
      name: 'IDFCFIRSTB',
      last: 100,
      todayOpen: 100,
      yesterdayHigh: 85.34,
      yesterdayLow: 83.22,
      previousClose: 83.69,
      quoteVerified: true,
      zonesVerified: true,
    };
    expect(isCatalogPlaceholderPrice(stock)).toBeTrue();
    expect(pressureRailDisplayLast(stock)).toBe(83.69);
  });

  it('detects stuck 100 LTP when previous close is realistic', () => {
    const stock: SymbolSnapshot = {
      ...row,
      name: 'CANBK',
      last: 100,
      todayOpen: 100,
      yesterdayHigh: 136.38,
      yesterdayLow: 132.5,
      previousClose: 132.96,
      quoteVerified: true,
    };
    expect(isCatalogPlaceholderPrice(stock)).toBeTrue();
  });

  it('requires broker-grade quotes on pressure rails when the cash session is closed', () => {
    const closedEveningIst = Math.floor(Date.parse('2026-12-08T19:00:00+05:30') / 1000);
    const unverified: SymbolSnapshot = {
      ...row,
      name: 'SBIN',
      last: 818,
      quoteVerified: true,
      quoteQuality: 'FallbackClose',
      zonesVerified: false,
      mark: 'RANGE BOUND',
    };
    expect(symbolPressureRailEligible(unverified, closedEveningIst)).toBeFalse();
    const verified: SymbolSnapshot = {
      ...unverified,
      quoteQuality: 'VerifiedClose',
      zonesVerified: true,
    };
    expect(symbolPressureRailEligible(verified, closedEveningIst)).toBeTrue();
  });

  it('shouldReplaceLiveAgent detects broker PnL changes with same updatedAt', () => {
    const base: LiveExecutionSnapshot = {
      featureEnabled: true,
      brokerConnected: true,
      marketSession: { phase: 'OPEN', isOpen: true, message: '', nextEventAt: null },
      armed: false,
      armedUntil: null,
      zoneAutoLiveArmed: false,
      zoneAutoLiveProduct: 'MIS',
      state: 'IDLE',
      pendingProposal: null,
      trades: [],
      brokerPositions: [],
      brokerOrders: [],
      brokerPnl: { totalPnl: 100, realisedPnl: 0, unrealisedPnl: 100, unrealisedPercent: 1 },
      events: [],
      eodPrompts: [],
      reconciliationStatus: 'OK',
      updatedAt: '2026-10-24T10:00:00+05:30',
    };
    const moved = {
      ...base,
      brokerPnl: { totalPnl: 150, realisedPnl: 0, unrealisedPnl: 150, unrealisedPercent: 1.5 },
    };
    expect(shouldReplaceLiveAgent(moved, base)).toBe(true);
    expect(shouldReplaceLiveAgent(base, base)).toBe(false);
  });

  it('buildPaperHistoryTrackTotals matches StrategyTrackRecordRow rollups', () => {
    const trades: PaperTradeHistoryItem[] = [
      {
        id: 'a',
        status: 'CLOSED',
        strategy: 'zone-b1-break-b2',
        underlying: 'NIFTY',
        direction: 'LONG',
        maxRisk: 500,
        maxReward: 1200,
        capitalRequired: 100_000,
        pnl: 200,
        exitReason: 'TARGET',
        createdAt: '2026-11-01T04:00:00Z',
        openedAt: '2026-11-01T04:01:00Z',
        closedAt: '2026-11-01T05:00:00Z',
        legs: [],
      },
      {
        id: 'b',
        status: 'OPEN',
        strategy: 'zone-b1-break-b2',
        underlying: 'NIFTY',
        direction: 'SHORT',
        maxRisk: 300,
        maxReward: 800,
        capitalRequired: 250_000,
        pnl: null,
        exitReason: null,
        createdAt: '2026-11-02T04:00:00Z',
        openedAt: '2026-11-02T04:01:00Z',
        closedAt: null,
        legs: [],
      },
    ];
    const totals = buildPaperHistoryTrackTotals(trades);
    expect(totals.peakLiveCapital).toBe(250_000);
    expect(totals.totalMaxRisk).toBe(800);
    expect(totals.totalMaxReward).toBe(2000);
  });

  it('inrMagnitudeInIndianWords formats crore and lakh', () => {
    expect(inrMagnitudeInIndianWords(23_237_274.01)).toBe('2.32 crore');
    expect(inrMagnitudeInIndianWords(1_000_000)).toBe('10 lakh');
    expect(inrMagnitudeInIndianWords(50_000)).toBeNull();
  });

  it('inrProfitLossInIndianWords includes profit or loss', () => {
    expect(inrProfitLossInIndianWords(23_237_274)).toBe('2.32 crore profit');
    expect(inrProfitLossInIndianWords(-14_565_015)).toBe('1.46 crore loss');
  });
});
