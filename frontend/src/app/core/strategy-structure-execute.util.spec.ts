import { PaperAgentSnapshot } from './board.models';
import {
  canExecuteFullStructure,
  estimateStructureCapital,
  parseStructureExecuteSnapshot,
} from './strategy-structure-execute.util';
import { StrategyLiveRecommendation, StrategyRecommendationOptionContract } from './strategies.models';

describe('strategy-structure-execute.util', () => {
  it('estimates net debit for dual long legs', () => {
    const legs = [
      { side: 'BUY', premium: 100, quantity: 1 },
      { side: 'BUY', premium: 80, quantity: 1 },
    ] as Parameters<typeof estimateStructureCapital>[0];
    const est = estimateStructureCapital(legs);
    expect(est.netDebit).toBe(180);
    expect(est.grossNotional).toBe(180);
  });

  it('flags multi-leg when contract has more than one leg', () => {
    const rec = { canPaperTrade: true, id: '1' } as StrategyLiveRecommendation;
    const contract = {
      available: true,
      multiLeg: true,
      legCount: 2,
      legs: [{}, {}],
    } as StrategyRecommendationOptionContract;
    expect(canExecuteFullStructure(rec, contract)).toBeTrue();
  });

  it('parses open position from snapshot', () => {
    const rec = { strategyId: 'zone-b1-break-b2', symbol: 'NIFTY' } as StrategyLiveRecommendation;
    const contract = { legCount: 2, legs: [{}, {}] } as StrategyRecommendationOptionContract;
    const snapshot = {
      pendingTrade: null,
      positions: [
        {
          id: 'trade-abc',
          underlying: 'NIFTY',
          openedAt: new Date().toISOString(),
          legs: [{ id: 'l1' }, { id: 'l2' }],
        },
      ],
      messages: [{ role: 'assistant', text: 'Auto-admitted', at: new Date().toISOString() }],
    } as unknown as PaperAgentSnapshot;
    const fb = parseStructureExecuteSnapshot(snapshot, rec, contract);
    expect(fb.tradeId).toBe('trade-abc');
    expect(fb.legCount).toBe(2);
    expect(fb.status).toBe('OPEN');
  });
});