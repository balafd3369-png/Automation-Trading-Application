import {
  ManualExecutionMode,
  ManualInstrumentType,
  ManualTransactionType,
} from '../core/manual-trading.models';
import { StrategyRecommendationLeg } from '../core/strategies.models';

export interface TradeTicketPositionContext {
  tradeId: string;
  quantity: number;
  entryPrice: number;
  currentPrice: number;
  pnl: number;
  direction: string;
}

export interface TradeTicketStrategyPreview {
  strategyName: string;
  headline?: string;
  structureSummary: string[];
  legs: StrategyRecommendationLeg[];
  multiLeg: boolean;
  primaryLegIndex: number | null;
}

export interface TradeTicketContext {
  instrumentType: ManualInstrumentType;
  displayName: string;
  exchange: string;
  symbol: string;
  underlying: string;
  transactionType: ManualTransactionType;
  ltp?: number | null;
  previousClose?: number | null;
  strike?: number | null;
  optionRight?: 'CE' | 'PE' | null;
  expiry?: string | null;
  executionMode?: ManualExecutionMode;
  position?: TradeTicketPositionContext | null;
  /** Full engine leg structure for strategy-sourced tickets (display only). */
  strategyPreview?: TradeTicketStrategyPreview | null;
}

export type TradeTicketStep = 'form' | 'preview';
