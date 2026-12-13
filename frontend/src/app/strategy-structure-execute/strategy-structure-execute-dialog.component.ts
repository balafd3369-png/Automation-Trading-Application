import { DecimalPipe } from '@angular/common';
import { ChangeDetectionStrategy, ChangeDetectorRef, Component, effect, inject } from '@angular/core';
import { catchError, finalize, of, take } from 'rxjs';

import { BoardService } from '../core/board.service';
import { StrategyStructureExecuteService } from '../core/strategy-structure-execute.service';
import {
  estimateStructureCapital,
  parseStructureExecuteSnapshot,
} from '../core/strategy-structure-execute.util';
import { TradingRefreshService } from '../core/trading-refresh.service';
import { StrategyRecommendationPreviewComponent } from '../shared/strategy-recommendation-preview.component';

@Component({
  selector: 'app-strategy-structure-execute-dialog',
  standalone: true,
  imports: [DecimalPipe, StrategyRecommendationPreviewComponent],
  templateUrl: './strategy-structure-execute-dialog.component.html',
  styleUrl: './strategy-structure-execute-dialog.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class StrategyStructureExecuteDialogComponent {
  private readonly execute = inject(StrategyStructureExecuteService);
  private readonly board = inject(BoardService);
  private readonly tradingRefresh = inject(TradingRefreshService);
  private readonly cdr = inject(ChangeDetectorRef);
  ctx = this.execute.view();

  constructor() {
    effect(() => {
      this.ctx = this.execute.view();
      this.cdr.markForCheck();
    });
  }

  capital() {
    const legs = this.ctx?.contract.legs ?? [];
    return estimateStructureCapital(legs);
  }

  close(): void {
    this.execute.close();
  }

  confirm(): void {
    const cur = this.ctx;
    if (!cur || cur.busy) {
      return;
    }
    this.execute.setExecuting();
    this.board
      .takeStrategyPaperTrade(cur.rec.strategyId, cur.rec.symbol)
      .pipe(
        catchError(() => {
          this.execute.setError('Could not execute paper structure. Check admin role and backend.');
          return of(null);
        }),
        finalize(() => this.cdr.markForCheck()),
        take(1),
      )
      .subscribe((snapshot) => {
        if (!snapshot) {
          return;
        }
        const feedback = parseStructureExecuteSnapshot(snapshot, cur.rec, cur.contract);
        this.execute.setResult(feedback);
        this.tradingRefresh.requestPaperRefresh();
        this.cdr.markForCheck();
      });
  }
}