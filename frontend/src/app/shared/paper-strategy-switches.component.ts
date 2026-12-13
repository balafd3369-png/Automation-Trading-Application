import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, ChangeDetectorRef, Component, DestroyRef, OnInit, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { catchError, finalize, of } from 'rxjs';
import { AuthService } from '../core/auth.service';
import { PaperStrategySwitch } from '../core/board.models';
import { BoardService } from '../core/board.service';

@Component({
  selector: 'app-paper-strategy-switches',
  standalone: true,
  imports: [DatePipe],
  templateUrl: './paper-strategy-switches.component.html',
  styleUrl: './paper-strategy-switches.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class PaperStrategySwitchesComponent implements OnInit {
  private readonly board = inject(BoardService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly cdr = inject(ChangeDetectorRef);
  readonly auth = inject(AuthService);

  switches: PaperStrategySwitch[] = [];
  loading = true;
  error = '';
  readonly busy = new Set<string>();

  get enabledCount(): number {
    return this.switches.filter((s) => s.enabled).length;
  }

  ngOnInit(): void {
    this.board
      .paperStrategySwitches()
      .pipe(
        catchError(() => {
          this.error = 'Could not load paper strategy switches.';
          return of([] as PaperStrategySwitch[]);
        }),
        finalize(() => {
          this.loading = false;
          this.cdr.markForCheck();
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((rows) => {
        this.switches = rows;
      });
  }

  toggle(row: PaperStrategySwitch): void {
    if (!this.auth.isAdmin || this.busy.has(row.strategyCode)) {
      return;
    }

    const next = !row.enabled;
    this.busy.add(row.strategyCode);
    this.error = '';
    this.board
      .setPaperStrategySwitch(row.strategyCode, next)
      .pipe(
        catchError((err) => {
          this.error = err?.error?.message ?? `Could not switch ${row.label}.`;
          return of(null);
        }),
        finalize(() => {
          this.busy.delete(row.strategyCode);
          this.cdr.markForCheck();
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((updated) => {
        if (updated) {
          this.switches = this.switches.map((s) => (s.strategyCode === updated.strategyCode ? updated : s));
        }
      });
  }
}
