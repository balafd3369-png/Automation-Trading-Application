import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { BoardResponse, ChartResponse } from './board.models';
import { BoardService } from './board.service';

describe('BoardService', () => {
  let service: BoardService;
  let httpMock: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [BoardService, provideHttpClient(), provideHttpClientTesting()],
    });
    service = TestBed.inject(BoardService);
    httpMock = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpMock.verify();
  });

  it('loads board snapshot from /api/board', async () => {
    const payload: BoardResponse = {
      counts: { buying: 1, selling: 2, rangeBound: 3 },
      symbols: [
        {
          name: 'NIFTY',
          last: 23300,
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
        },
      ],
      updatedAt: '2026-09-15T05:00:00Z',
      feed: 'm.Stock live',
    };

    const boardPromise = firstValueFrom(service.watch());
    const req = httpMock.expectOne('/api/board');
    expect(req.request.method).toBe('GET');
    req.flush(payload);

    const board = await boardPromise;
    expect(board.symbols[0].name).toBe('NIFTY');
    expect(board.feed).toBe('m.Stock live');
  });

  it('loads chart data with interval query param', async () => {
    const payload: ChartResponse = {
      name: 'NIFTY',
      last: 23300,
      b2: 23650,
      b1: 23588.08,
      s: 23458.72,
      s1: 23388.08,
      s2: 23150,
      candles: [{ time: 1726386300, open: 23500, high: 23520, low: 23480, close: 23300 }],
    };

    const chartPromise = firstValueFrom(service.chart('NIFTY', '5minute'));
    const req = httpMock.expectOne((r) => r.url === '/api/board/chart/NIFTY' && r.params.get('interval') === '5minute');
    req.flush(payload);

    const chart = await chartPromise;
    expect(chart.name).toBe('NIFTY');
    expect(chart.candles.length).toBe(1);
    expect(chart.candles[0].close).toBe(23300);
  });

  it('loads historical zones for the selected trade date', async () => {
    const zonesPromise = firstValueFrom(service.historicalZones('NIFTY', '2026-12-14'));
    const req = httpMock.expectOne(
      (request) =>
        request.url === '/api/board/historical-zones/NIFTY' &&
        request.params.get('date') === '2026-12-14',
    );
    expect(req.request.method).toBe('GET');
    req.flush({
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
    });

    const zones = await zonesPromise;
    expect(zones.tradeDate).toBe('2026-12-14');
    expect(zones.b1).toBe(25971.53);
  });

  it('URL-encodes stock symbols in historical-zone requests', () => {
    service.historicalZones('M&M', '2026-12-14').subscribe();
    const req = httpMock.expectOne(
      (request) =>
        request.url === '/api/board/historical-zones/M%26M' &&
        request.params.get('date') === '2026-12-14',
    );
    req.flush({
      name: 'M&M', tradeDate: '2026-12-14', todayOpen: 1,
      previousTradeDate: '2026-12-11', twoDaysAgoTradeDate: '2026-12-10',
      b2: 1, b1: 1, s: 1, s1: 1, s2: 1, source: 'timescale',
    });
  });

  it('loads one-month trade history', async () => {
    const historyPromise = firstValueFrom(service.tradeHistory('1m'));
    const req = httpMock.expectOne(
      (request) =>
        request.url === '/api/paper-agent/history' &&
        request.params.get('range') === '1m',
    );
    expect(req.request.method).toBe('GET');
    req.flush({
      userId: 'local-user',
      range: '1m',
      from: '2026-06-15T00:00:00Z',
      to: '2026-09-15T00:00:00Z',
      summary: {
        closedTrades: 1,
        winningTrades: 1,
        losingTrades: 0,
        openTrades: 0,
        realizedPnl: 500,
      },
      trades: [],
    });

    const history = await historyPromise;
    expect(history.summary.realizedPnl).toBe(500);
  });

  it('loads paper-agent snapshot with ranked decisions', async () => {
    const snapshotPromise = firstValueFrom(service.paperAgent());
    const req = httpMock.expectOne('/api/paper-agent');
    req.flush({
      paperMode: true,
      running: false,
      state: 'STOPPED',
      brokerAvailableFunds: null,
      brokerUtilizedFunds: null,
      config: null,
      realizedPnl: 0,
      unrealizedPnl: 0,
      totalPnl: 0,
      pendingTrade: null,
      positions: [],
      messages: [],
      updatedAt: '2026-09-15T10:00:00Z',
      marketRegime: { regime: 'TRENDING', dataTimestamp: '2026-09-15T10:00:00Z', isFresh: true, evidence: [] },
      recentDecisions: [{ id: 'd1', strategy: 'STOCK_ZONE_LONG', underlying: 'INFY', direction: 'BULLISH', evidenceScore: 75, accepted: true, evidence: ['trend=UP'], rejections: [], maxRisk: 500, maxReward: 1000, rewardRisk: 2, evaluatedAt: '2026-09-15T10:00:00Z', scoreMeaning: 'rule evidence' }],
      recentEvents: [],
      performance: { closedTrades: 0, winningTrades: 0, losingTrades: 0, winRatePercent: 0, realizedPnl: 0, unrealizedPnl: 0, grossRiskOpen: 0, targetHits: 0, stopLossHits: 0, trailingStopHits: 0, breakevenTrades: 0 },
      marketContext: [],
    });

    const snapshot = await snapshotPromise;
    expect(snapshot.recentDecisions?.[0].evidenceScore).toBe(75);
  });

  it('loads multi-leg paper trade history', async () => {
    const historyPromise = firstValueFrom(service.paperTrades('1m'));
    const req = httpMock.expectOne(
      (request) =>
        request.url === '/api/paper-agent/trades' &&
        request.params.get('range') === '1m',
    );
    req.flush({
      userId: 'local-user',
      range: '1m',
      summary: { closedTrades: 0, winningTrades: 0, losingTrades: 0, openTrades: 1, realizedPnl: 0, targetHits: 0, stopLossHits: 0, trailingStopHits: 0, breakevenTrades: 0 },
      trades: [{ id: 't1', status: 'OPEN', strategy: 'VERTICAL_DEBIT_SPREAD', underlying: 'NIFTY', direction: 'BULLISH', maxRisk: 2600, maxReward: 3900, pnl: null, exitReason: null, createdAt: '2026-09-15T10:00:00Z', openedAt: '2026-09-15T10:00:01Z', closedAt: null, legs: [] }],
    });

    const history = await historyPromise;
    expect(history.trades[0].strategy).toBe('VERTICAL_DEBIT_SPREAD');
  });

  it('loads B1 rejection zone backtest for a stock', async () => {
    const backtestPromise = firstValueFrom(service.zoneRejectionBacktest('FEDERALBNK'));
    const req = httpMock.expectOne('/api/paper-agent/backtest/zone-rejection/FEDERALBNK');
    expect(req.request.method).toBe('GET');
    req.flush({
      result: {
        symbol: 'FEDERALBNK',
        pattern: 'STOCK_B1_REJECTION_TO_S2',
        samples: 10,
        wins: 9,
        losses: 1,
        winRatePercent: 90,
        avgRewardPoints: 12.5,
        avgRiskPoints: 4.2,
      },
      qualifies: true,
      minWinRate: 90,
      minSamples: 8,
    });

    const backtest = await backtestPromise;
    expect(backtest.qualifies).toBe(true);
    expect(backtest.result.winRatePercent).toBe(90);
  });

  it('loads strategy catalog', async () => {
    const listPromise = firstValueFrom(service.strategies());
    const req = httpMock.expectOne('/api/strategies');
    expect(req.request.method).toBe('GET');
    req.flush([
      {
        id: 'bala-10am-high-fade',
        name: '10 AM High Fade to Day Low',
        author: 'Bala',
        summary: 'test',
        timeframe: '5 minute',
        session: 'NSE',
        status: 'catalog',
        tags: [],
        playbook: {
          intent: 'test',
          phases: [],
          primarySetup: {
            name: 'fade',
            direction: 'SHORT',
            validFromIst: '11:00',
            trigger: 'close below H10',
            target: 'day low',
            stopLoss: 'tight',
            reentry: 'once',
          },
          alternateSetup: null,
          risk: { maxAttemptsPerDay: '2', notes: '' },
        },
      },
    ]);

    const list = await listPromise;
    expect(list[0].id).toBe('bala-10am-high-fade');
  });
});
