import { HttpErrorResponse } from '@angular/common/http';
import { DestroyRef, Injectable, inject } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import {
  Observable,
  Subject,
  TimeoutError,
  catchError,
  exhaustMap,
  interval,
  map,
  of,
  share,
  startWith,
  switchMap,
} from 'rxjs';
import { environment } from '../../environments/environment';
import { BoardResponse } from './board.models';
import { BoardService } from './board.service';

export type BoardPollEvent =
  | { kind: 'data'; data: BoardResponse }
  | { kind: 'error'; message: string; authRequired?: boolean };

const BOARD_ERROR_MESSAGE = environment.production
  ? 'Market board is slow or unavailable. Wait a moment and refresh, or sign out and back in if it continues.'
  : 'Backend on port 45211 is not responding (board timed out). Run stop-app.ps1 then start-app.ps1, wait for the backend window, then refresh.';

@Injectable({ providedIn: 'root' })
export class BoardPollStore {
  private readonly board = inject(BoardService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly reload$ = new Subject<void>();
  private started = false;

  private readonly eventsInternal$ = this.reload$.pipe(
    startWith(undefined),
    switchMap(() =>
      interval(environment.boardPollMs).pipe(
        startWith(0),
        exhaustMap(() =>
          this.board.fetchBoard().pipe(
            map((data) => ({ kind: 'data' as const, data })),
            catchError((err: unknown) => of(boardPollErrorFrom(err))),
          ),
        ),
      ),
    ),
    share(),
  );

  readonly events$: Observable<BoardPollEvent> = this.eventsInternal$;

  start(): void {
    if (this.started) {
      return;
    }
    this.started = true;
    this.eventsInternal$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe();
  }

  retry(): void {
    this.reload$.next();
  }
}

function boardPollErrorFrom(err: unknown): BoardPollEvent {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 401 || err.status === 403) {
      return {
        kind: 'error',
        authRequired: true,
        message:
          'Your session is missing or expired. Sign in again to load the market board.',
      };
    }
    if (err.status === 0) {
      return {
        kind: 'error',
        message: 'Cannot reach the server. Check your connection, then tap Retry.',
      };
    }
  }
  if (err instanceof TimeoutError) {
    return {
      kind: 'error',
      message:
        'Market board timed out (server busy). Wait a few seconds and tap Retry — the chart may still be loading.',
    };
  }
  return { kind: 'error', message: BOARD_ERROR_MESSAGE };
}
