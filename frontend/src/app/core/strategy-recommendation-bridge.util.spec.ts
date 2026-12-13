import {
  filterRecommendationsForOptionUnderlying,
  isValidatedOptionContract,
  ticketContextFromStrategyContract,
} from './strategy-recommendation-bridge.util';
import { StrategyRecommendationOptionContract } from './strategies.models';

describe('strategy-recommendation-bridge.util', () => {
  it('filters live recommendations by option underlying', () => {
    const live = [
      { id: '1', symbol: 'NIFTY' },
      { id: '2', symbol: 'RELIANCE' },
    ] as Parameters<typeof filterRecommendationsForOptionUnderlying>[0];
    const filtered = filterRecommendationsForOptionUnderlying(live, 'NIFTY');
    expect(filtered.length).toBe(1);
    expect(filtered[0].id).toBe('1');
  });

  it('maps validated option contract to OPTION trade ticket context', () => {
    const contract: StrategyRecommendationOptionContract = {
      available: true,
      validated: true,
      validationErrors: [],
      strategyId: 'bala-10am-high-fade',
      strategyName: 'Ten AM fade',
      underlying: 'NIFTY',
      direction: 'BEARISH',
      headline: '',
      reason: [],
      instrumentType: 'OPTION',
      symbol: 'NIFTY 25500 PE',
      expiryYmd: '2026-11-27',
      strike: 25_500,
      optionRight: 'PE',
      premium: 112.5,
      quantity: 1,
      multiLeg: true,
      legCount: 2,
      legs: [
        {
          instrumentType: 'OPTION',
          side: 'BUY',
          symbol: 'NIFTY 25500 PE',
          underlying: 'NIFTY',
          strike: 25_500,
          optionRight: 'PE',
          expiryYmd: '2026-11-27',
          premium: 112.5,
          quantity: 1,
        },
        {
          instrumentType: 'OPTION',
          side: 'BUY',
          symbol: 'NIFTY 25400 PE',
          underlying: 'NIFTY',
          strike: 25_400,
          optionRight: 'PE',
          expiryYmd: '2026-11-27',
          premium: 95,
          quantity: 1,
        },
      ],
      structureSummary: ['Ten AM fade', 'BUY NIFTY PE 25500', 'BUY NIFTY PE 25400'],
      primaryLegIndex: 0,
    };
    expect(isValidatedOptionContract(contract)).toBeTrue();
    const ctx = ticketContextFromStrategyContract(contract, 'PAPER');
    expect(ctx.instrumentType).toBe('OPTION');
    expect(ctx.optionRight).toBe('PE');
    expect(ctx.strike).toBe(25_500);
    expect(ctx.expiry).toBe('2026-11-27');
    expect(ctx.ltp).toBe(112.5);
    expect(ctx.strategyPreview?.legs.length).toBe(2);
    expect(ctx.strategyPreview?.multiLeg).toBeTrue();
  });
});