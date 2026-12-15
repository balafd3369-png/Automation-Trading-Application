import { DatePipe, DecimalPipe, NgClass } from '@angular/common';
import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  OnDestroy,
  OnInit,
  inject,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Subscription, catchError, interval, of, startWith, switchMap } from 'rxjs';
import { stashMarketSymbolPick } from '../core/app-navigation.util';
import { BoardService } from '../core/board.service';
import { MAJOR_EQUITY_COUNT, isMajorEquity } from '../core/major-equity-universe';
import {
  OpenVsZoneBandKey,
  OpenVsZonesBoardResponse,
  OpenVsZonesRow,
} from '../core/user-dashboard.models';

type Segment = 'indices' | 'major' | 'all';
type PriceBasis = 'ltp' | 'open';

interface ZoneLane {
  key: OpenVsZoneBandKey;
  title: string;
  subtitle: string;
  tone: 'b2' | 'b1' | 'neutral' | 's1s2' | 's1' | 's2';
}

interface LadderStep {
  key: 'b2' | 'b1' | 's1' | 's2' | 'ltp';
  label: string;
  value: number;
  pct?: number | null;
}

const LANES: ZoneLane[] = [
  { key: 'aboveB2', title: 'Above B2', subtitle: 'Breakout / gap-up', tone: 'b2' },
  { key: 'aboveB1', title: 'Above B1', subtitle: 'Bullish, under B2', tone: 'b1' },
  { key: 'betweenS1B1', title: 'S1 – B1', subtitle: 'Value / range', tone: 'neutral' },
  { key: 'betweenS1S2', title: 'S2 – S1', subtitle: 'Sell band', tone: 's1s2' },
  { key: 'belowS1', title: 'Below S1', subtitle: 'Weak', tone: 's1' },
  { key: 'belowS2', title: 'Below S2', subtitle: 'Deep / gap-down', tone: 's2' },
];

@Component({
  selector: 'app-zone-trading-board',
  standalone: true,
  imports: [DecimalPipe, DatePipe, NgClass, RouterLink],
  templateUrl: './zone-trading-board.component.html',
  styleUrl: './zone-trading-board.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ZoneTradingBoardComponent implements OnInit, OnDestroy {
  private readonly board = inject(BoardService);
  private readonly router = inject(Router);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly lanes = LANES;
  readonly majorCount = MAJOR_EQUITY_COUNT;

  data: OpenVsZonesBoardResponse | null = null;
  error = '';
  segment: Segment = 'major';
  basis: PriceBasis = 'ltp';
  query = '';
  private poll?: Subscription;

  ngOnInit(): void {
    // A failed request must not end the poll; the board keeps its last data and recovers on the next tick.
    this.poll = interval(12_000)
      .pipe(
        startWith(0),
        switchMap(() => this.board.openVsZones().pipe(catchError(() => of(null)))),
      )
      .subscribe((payload) => {
        if (payload) {
          this.data = payload;
          this.error = '';
        } else if (!this.data) {
          this.error = 'Could not load zone board. Retrying…';
        }
        this.cdr.markForCheck();
      });
  }

  ngOnDestroy(): void {
    this.poll?.unsubscribe();
  }

  setSegment(segment: Segment): void {
    this.segment = segment;
    this.cdr.markForCheck();
  }

  setBasis(basis: PriceBasis): void {
    this.basis = basis;
    this.cdr.markForCheck();
  }

  onSearch(event: Event): void {
    this.query = (event.target as HTMLInputElement).value.trim().toUpperCase();
    this.cdr.markForCheck();
  }

  segmentRows(): OpenVsZonesRow[] {
    if (!this.data) {
      return [];
    }
    let list: OpenVsZonesRow[];
    switch (this.segment) {
      case 'indices':
        list = [...this.data.indices];
        break;
      case 'major':
        list = this.data.stocks.filter((r) => isMajorEquity(r.name));
        break;
      default:
        list = [...this.data.stocks];
    }
    const q = this.query;
    if (q) {
      list = list.filter((r) => r.name.toUpperCase().includes(q));
    }
    return list;
  }

  bandKey(row: OpenVsZonesRow): OpenVsZoneBandKey {
    return this.basis === 'ltp' ? row.ltpBandKey : row.openBandKey;
  }

  rowsInLane(key: OpenVsZoneBandKey): OpenVsZonesRow[] {
    return this.segmentRows()
      .filter((r) => this.bandKey(r) === key)
      .sort((a, b) => a.name.localeCompare(b.name));
  }

  laneCount(key: OpenVsZoneBandKey): number {
    return this.rowsInLane(key).length;
  }

  trade(row: OpenVsZonesRow): void {
    stashMarketSymbolPick(row.name);
    void this.router.navigateByUrl('/market');
  }

  changePct(row: OpenVsZonesRow): number | null {
    if (!row.todayOpen) {
      return null;
    }
    return ((row.last - row.todayOpen) / row.todayOpen) * 100;
  }

  /** Levels high → low with the live price slotted in where it currently sits. */
  ladder(row: OpenVsZonesRow): LadderStep[] {
    const raw: LadderStep[] = [
      { key: 'b2', label: 'B2', value: row.b2 },
      { key: 'b1', label: 'B1', value: row.b1 },
      { key: 's1', label: 'S1', value: row.s1 },
      { key: 's2', label: 'S2', value: row.s2 },
    ];
    const levels: LadderStep[] = raw
      .filter((l) => Number.isFinite(l.value) && l.value > 0)
      .map((l) => ({ ...l, pct: row.last ? ((l.value - row.last) / row.last) * 100 : null }));
    const steps: LadderStep[] = [];
    let placed = false;
    for (const level of levels) {
      if (!placed && row.last >= level.value) {
        steps.push({ key: 'ltp', label: 'LTP', value: row.last });
        placed = true;
      }
      steps.push(level);
    }
    if (!placed) {
      steps.push({ key: 'ltp', label: 'LTP', value: row.last });
    }
    return steps;
  }

  moveTone(row: OpenVsZonesRow): 'up' | 'down' | 'flat' {
    const move = (row.sessionMove ?? '').toLowerCase();
    if (move.startsWith('rising')) {
      return 'up';
    }
    if (move.startsWith('falling')) {
      return 'down';
    }
    return 'flat';
  }

  trackRow(_i: number, row: OpenVsZonesRow): string {
    return row.name;
  }
}