import { Observable, map, of } from 'rxjs';

import { BoardService } from './board.service';
import {
  StrategyLiveRecommendation,
  StrategyRecommendationOptionContract,
} from './strategies.models';
import { ManualExecutionMode } from './manual-trading.models';
import {
  OptionContractTicket,
  contextFromOption,
  contextFromRecommendation,
} from './trade-ticket.util';
import { TradeTicketContext, TradeTicketStrategyPreview } from '../trade-ticket/trade-ticket.models';

export function isValidatedOptionContract(
  contract: StrategyRecommendationOptionContract,
): contract is StrategyRecommendationOptionContract & {
  instrumentType: 'OPTION';
  expiryYmd: string;
  strike: number;
  optionRight: 'CE' | 'PE';
  premium: number;
} {
  return (
    contract.available
    && contract.validated
    && contract.instrumentType === 'OPTION'
    && !!contract.expiryYmd
    && contract.strike != null
    && contract.strike > 0
    && (contract.optionRight === 'CE' || contract.optionRight === 'PE')
    && contract.premium != null
    && contract.premium > 0
  );
}

export function buildStrategyPreviewFromContract(
  contract: StrategyRecommendationOptionContract,
): TradeTicketStrategyPreview | null {
  if (!contract.available || (!contract.legs?.length && !contract.structureSummary?.length)) {
    return null;
  }
  return {
    strategyName: contract.strategyName,
    headline: contract.headline,
    structureSummary: contract.structureSummary ?? [],
    legs: contract.legs ?? [],
    multiLeg: contract.multiLeg,
    primaryLegIndex: contract.primaryLegIndex,
  };
}

export function ticketContextFromStrategyContract(
  contract: StrategyRecommendationOptionContract,
  mode: ManualExecutionMode,
  transactionSide: 'BUY' | 'SELL' = 'BUY',
): TradeTicketContext {
  const strategyPreview = buildStrategyPreviewFromContract(contract);
  if (isValidatedOptionContract(contract)) {
    const ticket: OptionContractTicket = {
      underlying: contract.underlying,
      expiry: contract.expiryYmd,
      strike: contract.strike,
      side: contract.optionRight,
      last: contract.premium,
      previousClose: contract.premium,
    };
    return {
      ...contextFromOption(
        ticket,
        transactionSide,
        contract.symbol?.trim() || undefined,
        mode,
      ),
      strategyPreview,
    };
  }

  return {
    ...contextFromRecommendation(
      contract.underlying,
      contract.direction,
      contract.premium ?? 0,
      mode,
    ),
    strategyPreview,
  };
}

export function formatStrategyContractSummary(contract: StrategyRecommendationOptionContract): string {
  if (contract.structureSummary?.length) {
    return contract.structureSummary.join(' · ');
  }
  if (contract.legs?.length) {
    return contract.legs
      .map((leg) => `${leg.side} ${leg.underlying} ${leg.optionRight ?? ''} ${leg.strike ?? ''}`.trim())
      .join(' · ');
  }
  if (isValidatedOptionContract(contract)) {
    return `${contract.strike} ${contract.optionRight} · ${contract.expiryYmd}`;
  }
  return contractValidationMessage(contract) ?? 'Structure pending';
}

export function resolveStrategyRecommendationContract(
  board: BoardService,
  rec: StrategyLiveRecommendation,
): Observable<StrategyRecommendationOptionContract> {
  return board.recommendationOptionContract(rec.strategyId, rec.symbol);
}

export function buildStrategyOptionTradeTicket(
  board: BoardService,
  rec: StrategyLiveRecommendation,
  mode: ManualExecutionMode = 'PAPER',
): Observable<TradeTicketContext> {
  return resolveStrategyRecommendationContract(board, rec).pipe(
    map((contract) => ticketContextFromStrategyContract(contract, mode)),
  );
}

export function strategyContractForWorkbench(
  contract: StrategyRecommendationOptionContract,
): { underlying: string; expiry: string; strike: number; side: 'CE' | 'PE' } | null {
  if (!isValidatedOptionContract(contract)) {
    return null;
  }
  return {
    underlying: contract.underlying,
    expiry: contract.expiryYmd,
    strike: contract.strike,
    side: contract.optionRight,
  };
}

export function contractValidationMessage(contract: StrategyRecommendationOptionContract): string | null {
  if (!contract.available) {
    return contract.validationErrors[0] ?? 'Recommendation contract unavailable.';
  }
  if (contract.instrumentType === 'OPTION' && !contract.validated) {
    return contract.validationErrors.join(' ') || 'Option contract failed validation.';
  }
  return null;
}

export function recommendationMatchesOptionUnderlying(
  rec: StrategyLiveRecommendation,
  optionUnderlying: string,
): boolean {
  return rec.symbol.trim().toUpperCase() === optionUnderlying.trim().toUpperCase();
}

export function filterRecommendationsForOptionUnderlying(
  liveNow: StrategyLiveRecommendation[],
  optionUnderlying: string,
): StrategyLiveRecommendation[] {
  const u = optionUnderlying.trim().toUpperCase();
  return liveNow.filter((r) => r.symbol.trim().toUpperCase() === u);
}

/** Fallback ticket when bridge API fails (legacy stock/future path). */
export function fallbackRecommendationTicket(
  rec: StrategyLiveRecommendation,
  mode: ManualExecutionMode,
): TradeTicketContext {
  return contextFromRecommendation(rec.symbol, rec.direction, rec.entryPrice, mode);
}

export function emptyContractFallback(
  rec: StrategyLiveRecommendation,
  mode: ManualExecutionMode,
): Observable<TradeTicketContext> {
  return of(fallbackRecommendationTicket(rec, mode));
}