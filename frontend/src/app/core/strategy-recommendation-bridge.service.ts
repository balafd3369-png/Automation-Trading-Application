import { Injectable, inject } from '@angular/core';
import { Observable, catchError, map, of } from 'rxjs';

import { BoardService } from './board.service';
import {
  fallbackRecommendationTicket,
  resolveStrategyRecommendationContract,
  ticketContextFromStrategyContract,
} from './strategy-recommendation-bridge.util';
import { StrategyLiveRecommendation, StrategyRecommendationOptionContract } from './strategies.models';
import { ManualExecutionMode } from './manual-trading.models';
import { TradeTicketService } from './trade-ticket.service';
import { TradeTicketContext } from '../trade-ticket/trade-ticket.models';

@Injectable({ providedIn: 'root' })
export class StrategyRecommendationBridgeService {
  private readonly board = inject(BoardService);
  private readonly tickets = inject(TradeTicketService);

  resolveContract(
    rec: StrategyLiveRecommendation,
  ): Observable<StrategyRecommendationOptionContract> {
    return resolveStrategyRecommendationContract(this.board, rec).pipe(
      catchError(() =>
        of({
          available: false,
          validated: false,
          validationErrors: ['Could not resolve strategy contract.'],
          strategyId: rec.strategyId,
          strategyName: rec.strategyName,
          underlying: rec.symbol,
          direction: rec.direction,
          headline: rec.headline,
          reason: rec.whyNow,
          instrumentType: '',
          symbol: null,
          expiryYmd: null,
          strike: null,
          optionRight: null,
          premium: null,
          quantity: null,
          multiLeg: false,
          legCount: 0,
          legs: [],
          structureSummary: [],
          primaryLegIndex: null,
        }),
      ),
    );
  }

  buildTradeTicketContext(
    rec: StrategyLiveRecommendation,
    mode: ManualExecutionMode = 'PAPER',
  ): Observable<TradeTicketContext> {
    return resolveStrategyRecommendationContract(this.board, rec).pipe(
      map((contract) => ticketContextFromStrategyContract(contract, mode)),
      catchError(() => of(fallbackRecommendationTicket(rec, mode))),
    );
  }

  openTradeTicket(rec: StrategyLiveRecommendation, mode: ManualExecutionMode = 'PAPER'): void {
    this.buildTradeTicketContext(rec, mode).subscribe((ctx) => {
      this.tickets.open(ctx);
    });
  }

  openTradeTicketFromContract(
    contract: StrategyRecommendationOptionContract,
    mode: ManualExecutionMode = 'PAPER',
  ): void {
    const ctx = ticketContextFromStrategyContract(contract, mode);
    this.tickets.open(ctx);
  }

  mapContractForDisplay(
    rec: StrategyLiveRecommendation,
  ): Observable<{ rec: StrategyLiveRecommendation; contract: StrategyRecommendationOptionContract }> {
    return this.resolveContract(rec).pipe(map((contract) => ({ rec, contract })));
  }
}