import { PaperAgentSnapshot, PaperPosition, PaperTradeProposal } from './board.models';
import { StrategyLiveRecommendation, StrategyRecommendationLeg, StrategyRecommendationOptionContract } from './strategies.models';

export interface StrategyStructureCapitalEstimate {
  netDebit: number;
  grossNotional: number;
}

export function estimateStructureCapital(legs: StrategyRecommendationLeg[]): StrategyStructureCapitalEstimate {
  let netDebit = 0;
  let grossNotional = 0;
  for (const leg of legs) {
    const notional = (leg.premium ?? 0) * (leg.quantity ?? 1);
    grossNotional += Math.abs(notional);
    netDebit += leg.side === 'BUY' ? notional : -notional;
  }
  return { netDebit, grossNotional };
}

export function canExecuteFullStructure(
  rec: StrategyLiveRecommendation,
  contract: StrategyRecommendationOptionContract | undefined,
): boolean {
  if (!rec.canPaperTrade || !contract?.available) {
    return false;
  }
  const legCount = contract.legs?.length || contract.legCount || 0;
  return contract.multiLeg && legCount > 1;
}

export interface StrategyStructureExecuteFeedback {
  tradeId: string | null;
  strategyId: string;
  legCount: number;
  status: string;
  detail: string;
}

export function parseStructureExecuteSnapshot(
  snapshot: PaperAgentSnapshot,
  rec: StrategyLiveRecommendation,
  contract: StrategyRecommendationOptionContract,
): StrategyStructureExecuteFeedback {
  const strategyId = rec.strategyId;
  const lastMsg = [...(snapshot.messages ?? [])].reverse().find((m) => m.role === 'assistant')?.text ?? '';

  if (/blocked|expired|unavailable|cancelled|no active/i.test(lastMsg)) {
    return {
      tradeId: null,
      strategyId,
      legCount: contract.legs.length,
      status: 'REJECTED',
      detail: lastMsg,
    };
  }

  const pending = snapshot.pendingTrade as PaperTradeProposal | null;
  if (pending && pending.underlying?.toUpperCase() === rec.symbol.toUpperCase()) {
    const legs = pending.legs?.length ?? contract.legCount;
    return {
      tradeId: pending.id,
      strategyId,
      legCount: legs,
      status: pending.legs?.length ? 'PROPOSED' : 'PROPOSED',
      detail: lastMsg || `Proposal created with ${legs} leg(s). Confirm via agent if auto-admit is off.`,
    };
  }

  const position = findNewestStructurePosition(snapshot.positions, rec.symbol);
  if (position) {
    const legCount = position.legs?.length ?? contract.legCount;
    return {
      tradeId: position.id,
      strategyId,
      legCount,
      status: 'OPEN',
      detail: lastMsg || `Paper structure opened with ${legCount} leg(s).`,
    };
  }

  return {
    tradeId: null,
    strategyId,
    legCount: contract.legCount,
    status: 'UNKNOWN',
    detail: lastMsg || 'Request sent; refresh Trades or Paper agent for status.',
  };
}

function findNewestStructurePosition(positions: PaperPosition[], underlying: string): PaperPosition | null {
  const u = underlying.trim().toUpperCase();
  const matches = (positions ?? []).filter(
    (p) => (p.underlying ?? p.symbol).trim().toUpperCase() === u,
  );
  if (!matches.length) {
    return null;
  }
  return matches
    .slice()
    .sort((a, b) => Date.parse(b.openedAt) - Date.parse(a.openedAt))[0];
}