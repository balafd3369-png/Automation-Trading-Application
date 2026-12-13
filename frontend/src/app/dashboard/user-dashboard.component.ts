import { DatePipe, DecimalPipe } from '@angular/common';
import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  OnDestroy,
  OnInit,
  inject,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Subscription, catchError, forkJoin, of } from 'rxjs';
import { BoardService } from '../core/board.service';
import { AuthService } from '../core/auth.service';
import { ManualOrder, ManualTradeHistoryItem } from '../core/manual-trading.models';
import { UserDashboardSummary } from '../core/user-dashboard.models';
import { BoardPollStore } from '../core/board-poll.store';
import { SymbolSnapshot } from '../core/board.models';

const INDEX_SYMBOLS = ['NIFTY', 'BANKNIFTY', 'FINNIFTY', 'MIDCPNIFTY'];
const DISPLAY_NAMES: Record<string, string> = {
  NIFTY: 'NIFTY 50',
  BANKNIFTY: 'BANK NIFTY',
  FINNIFTY: 'FIN NIFTY',
  MIDCPNIFTY: 'MIDCAP NIFTY',
};
// Keep up to 90 price ticks per symbol (6 hrs @ 4 s poll = ~5400, capped at 90 for sparkline perf)
const SPARKLINE_MAX = 90;

interface DashboardActivityItem {
  id: string;
  label: string;
  text: string;
  at: string;
}

interface TodayStats {
  tradeCount: number;
  pnl: number;
  winRate: number;
  best: number | null;
  worst: number | null;
}

export interface IndexQuote {
  name: string;
  displayName: string;
  last: number;
  prevClose: number;
  change: number;
  changePct: number;
  sign: -1 | 0 | 1;
  dayHigh: number;
  dayLow: number;
  sparkPoints: string; // SVG polyline points attribute
  isLive: boolean;     // true only when quoteQuality === VerifiedLive
}

@Component({
  selector: 'app-user-dashboard',
  standalone: true,
  imports: [DecimalPipe, DatePipe, RouterLink],
  templateUrl: './user-dashboard.component.html',
  styleUrl: './user-dashboard.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class UserDashboardComponent implements OnInit, OnDestroy {
  private readonly boardSvc = inject(BoardService);
  private readonly boardPoll = inject(BoardPollStore);
  readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly cdr = inject(ChangeDetectorRef);

  summary: UserDashboardSummary | null = null;
  loadError = '';
  recentTrades: ManualTradeHistoryItem[] = [];
  activityItems: DashboardActivityItem[] = [];
  todayStats: TodayStats = { tradeCount: 0, pnl: 0, winRate: 0, best: null, worst: null };

  indexQuotes: IndexQuote[] = [];
  boardConnected = false;

  private readonly priceHistory = new Map<string, number[]>();
  private sub?: Subscription;

  ngOnInit(): void {
    // Portfolio / trades summary
    forkJoin({
      summary: this.boardSvc.userDashboard().pipe(catchError(() => of(null))),
      manual: this.boardSvc.manualTrading('PAPER').pipe(catchError(() => of(null))),
    }).subscribe(({ summary, manual }) => {
      if (!summary) {
        this.loadError = 'Could not load dashboard. Check that the backend is running.';
        this.cdr.markForCheck();
        return;
      }
      this.summary = summary;
      const history = manual?.tradeHistory ?? [];
      this.recentTrades = [...history]
        .sort((a, b) => Date.parse(b.createdAt) - Date.parse(a.createdAt))
        .slice(0, 8);
      this.todayStats = this.computeTodayStats(history);
      this.activityItems = this.buildActivity(history, manual?.orders ?? []);
      this.cdr.markForCheck();
    });

    // Live index quotes from board poll (every 4 s)
    this.boardPoll.start();
    this.sub = this.boardPoll.events$.subscribe((evt) => {
      if (evt.kind === 'data') {
        this.boardConnected = true;
        const snaps = evt.data.symbols.filter((s) => INDEX_SYMBOLS.includes(s.name));
        for (const snap of snaps) {
          this.addPriceHistory(snap.name, snap.last);
        }
        if (snaps.length > 0) {
          this.indexQuotes = INDEX_SYMBOLS.map((sym) =>
            snaps.find((s) => s.name === sym),
          )
            .filter((s): s is SymbolSnapshot => !!s)
            .map((s) => this.buildIndexQuote(s));
          this.cdr.markForCheck();
        }
      } else {
        this.boardConnected = false;
        this.cdr.markForCheck();
      }
    });
  }

  ngOnDestroy(): void {
    this.sub?.unsubscribe();
  }

  // ── Sparkline helpers ───────────────────────────────────────────────────────

  private addPriceHistory(name: string, price: number): void {
    if (!this.priceHistory.has(name)) {
      this.priceHistory.set(name, []);
    }
    const h = this.priceHistory.get(name)!;
    // Avoid duplicate consecutive prices (market closed / same tick)
    if (h.length === 0 || h[h.length - 1] !== price) {
      h.push(price);
    }
    if (h.length > SPARKLINE_MAX) h.shift();
  }

  private buildIndexQuote(snap: SymbolSnapshot): IndexQuote {
    const history = this.priceHistory.get(snap.name) ?? [];
    const isLive = snap.quoteQuality === 'VerifiedLive';
    const isSeed = snap.quoteQuality === 'SeedData' || snap.quoteQuality === 'Placeholder' || !snap.quoteQuality;

    // When seed/placeholder, use previousClose as the meaningful display price;
    // the raw `last` is a catalog stub (e.g. 51,183 for BANKNIFTY) that is NOT today's close.
    const displayLast =
      isSeed && snap.previousClose > 0 ? snap.previousClose : snap.last;

    // For change calculation: when seed, no meaningful intraday change is known → 0
    const prevClose = snap.previousClose && snap.previousClose > 0 ? snap.previousClose : displayLast;
    const change = isSeed ? 0 : displayLast - prevClose;
    const changePct = !isSeed && prevClose > 0 ? (change / prevClose) * 100 : 0;

    // Seed sparkline with just [displayLast] flat line when no live history
    const prices = history.length >= 2 ? history : [displayLast, displayLast];
    return {
      name: snap.name,
      displayName: DISPLAY_NAMES[snap.name] ?? snap.name,
      last: displayLast,
      prevClose,
      change,
      changePct,
      sign: change > 0.01 ? 1 : change < -0.01 ? -1 : 0,
      dayHigh: Math.max(...prices),
      dayLow: Math.min(...prices),
      sparkPoints: this.buildSparkPoints(prices),
      isLive,
    };
  }

  private buildSparkPoints(prices: number[]): string {
    const W = 120, H = 30, PAD = 2;
    const minP = Math.min(...prices);
    const maxP = Math.max(...prices);
    const range = maxP - minP || 1;
    return prices
      .map((p, i) => {
        const x = PAD + (i / Math.max(prices.length - 1, 1)) * (W - PAD * 2);
        const y = H - PAD - ((p - minP) / range) * (H - PAD * 2);
        return `${x.toFixed(1)},${y.toFixed(1)}`;
      })
      .join(' ');
  }

  // ── Utility ─────────────────────────────────────────────────────────────────

  tradeTimeLabel(t: ManualTradeHistoryItem): string {
    const raw = t.closedAt ?? t.openedAt ?? t.createdAt;
    return new Date(raw).toLocaleString('en-IN', {
      day: 'numeric',
      month: 'short',
      hour: '2-digit',
      minute: '2-digit',
      hour12: false,
      timeZone: 'Asia/Kolkata',
    });
  }

  logout(): void {
    this.auth.logout().subscribe(() => void this.router.navigateByUrl('/login'));
  }

  private istDateKey(iso: string): string {
    return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Kolkata' }).format(new Date(iso));
  }

  private todayIstKey(): string {
    return new Intl.DateTimeFormat('en-CA', { timeZone: 'Asia/Kolkata' }).format(new Date());
  }

  private computeTodayStats(history: ManualTradeHistoryItem[]): TodayStats {
    const today = this.todayIstKey();
    const todayTrades = history.filter((t) => {
      const keys = [t.createdAt, t.openedAt, t.closedAt].filter(Boolean) as string[];
      return keys.some((k) => this.istDateKey(k) === today);
    });
    const closedToday = todayTrades.filter(
      (t) => t.status === 'CLOSED' && t.closedAt && this.istDateKey(t.closedAt) === today,
    );
    const pnls = closedToday.map((t) => t.pnl ?? 0);
    const pnl = pnls.reduce((a, b) => a + b, 0);
    const wins = closedToday.filter((t) => (t.pnl ?? 0) > 0).length;
    const winRate = closedToday.length > 0 ? (wins * 100) / closedToday.length : 0;
    return {
      tradeCount: todayTrades.length,
      pnl,
      winRate,
      best: pnls.length ? Math.max(...pnls) : null,
      worst: pnls.length ? Math.min(...pnls) : null,
    };
  }

  private buildActivity(
    history: ManualTradeHistoryItem[],
    orders: ManualOrder[],
  ): DashboardActivityItem[] {
    const items: DashboardActivityItem[] = [];
    for (const o of orders.slice(0, 8)) {
      items.push({
        id: `o-${o.id}`,
        label: 'Order',
        text: `${o.transactionType} ${o.symbol} · ${o.status}`,
        at: o.createdAt,
      });
    }
    for (const t of history.slice(0, 5)) {
      const pnlText = t.pnl != null ? ` · ₹${t.pnl.toFixed(0)}` : '';
      items.push({
        id: `t-${t.id}`,
        label: t.status === 'CLOSED' ? 'Closed' : 'Trade',
        text: `${t.underlying} ${t.direction}${pnlText}`,
        at: t.closedAt ?? t.openedAt ?? t.createdAt,
      });
    }
    return items.sort((a, b) => Date.parse(b.at) - Date.parse(a.at)).slice(0, 12);
  }
}
