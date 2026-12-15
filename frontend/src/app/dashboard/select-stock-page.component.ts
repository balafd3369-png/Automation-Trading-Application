import { DatePipe, DecimalPipe, NgClass, NgTemplateOutlet } from '@angular/common';
import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  OnDestroy,
  OnInit,
  inject,
} from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { Observable, Subscription, catchError, forkJoin, interval, of, startWith, switchMap } from 'rxjs';
import { stashMarketSymbolPick } from '../core/app-navigation.util';
import { GAP_PLAYBOOK_ROLLOUT } from '../core/gap-strategy.util';
import { BoardService } from '../core/board.service';
import {
  OpenVsZoneBandKey,
  OpenVsZonesBoardResponse,
  OpenVsZonesRow,
  ZoneAnalyzerPatternDetailResponse,
  GapAnalyzerPlaybookRow,
  GapAnalyzerResponse,
  GapAnalyzerTradeRow,
  ReversalScanResponse,
  ReversalScanRow,
  TrapFallFormationResponse,
  TrapFallFormationRow,
  ZoneStockAnalyzerResponse,
  ZoneStockAnalyzerRow,
} from '../core/user-dashboard.models';
import {
  ZoneAnalyzerAlertSettings,
  ensureNotificationPermission,
  fireAnalyzerNotification,
  loadAnalyzerAlertSettings,
  loadSeenAlertKeys,
  persistSeenAlertKeys,
  saveAnalyzerAlertSettings,
} from '../core/zone-analyzer-alerts.util';

type KindTab = 'stocks' | 'indices' | 'all' | 'options' | 'futures';
type ViewMode = 'screener' | 'analyzer';

interface ZoneColumn {
  key: OpenVsZoneBandKey;
  title: string;
  hint: string;
  tone: 'up' | 'mid' | 'down';
  identity: string;
}

const ZONE_COLUMNS: ZoneColumn[] = [
  { key: 'aboveB2', title: 'Above B2', hint: 'Strongest open · gap-up scenario', tone: 'up', identity: 'b2' },
  { key: 'aboveB1', title: 'Above B1', hint: 'Bullish open · below B2 resistance', tone: 'up', identity: 'b1' },
  {
    key: 'betweenS1B1',
    title: 'Between S1 & B1',
    hint: 'Neutral · inside value zone',
    tone: 'mid',
    identity: 'neutral',
  },
  {
    key: 'betweenS1S2',
    title: 'Between S1 & S2',
    hint: 'Sell-band open · watch S2',
    tone: 'down',
    identity: 's1s2',
  },
  { key: 'belowS1', title: 'Below S1', hint: 'Weak open · may target S2', tone: 'down', identity: 's1' },
  { key: 'belowS2', title: 'Below S2', hint: 'Deepest open · gap-down', tone: 'down', identity: 's2' },
];

const MARKET_INDEX_TICKERS = [
  { label: 'NIFTY', match: 'NIFTY' },
  { label: 'BANKNIFTY', match: 'BANKNIFTY' },
  { label: 'FINNIFTY', match: 'FINNIFTY' },
  { label: 'MIDCAP', match: 'MIDCP' },
  { label: 'VIX', match: 'VIX' },
] as const;

@Component({
  selector: 'app-select-stock',
  standalone: true,
  imports: [DecimalPipe, DatePipe, NgClass, NgTemplateOutlet, RouterLink],
  templateUrl: './select-stock-page.component.html',
  styleUrl: './select-stock-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class SelectStockPageComponent implements OnInit, OnDestroy {
  private readonly board = inject(BoardService);
  private readonly router = inject(Router);
  private readonly cdr = inject(ChangeDetectorRef);

  readonly columns = ZONE_COLUMNS;

  viewMode: ViewMode = 'screener';
  data: OpenVsZonesBoardResponse | null = null;
  /** Lightweight analyzer payload for screener side rail (top opportunities). */
  screenerAnalyzer: ZoneStockAnalyzerResponse | null = null;
  analyzer: ZoneStockAnalyzerResponse | null = null;
  activeBandKey: OpenVsZoneBandKey = 'aboveB2';
  selectedScreenerRow: OpenVsZonesRow | null = null;
  reversal: ReversalScanResponse | null = null;
  trapFall: TrapFallFormationResponse | null = null;
  gapAnalyzer: GapAnalyzerResponse | null = null;
  error = '';
  kind: KindTab = 'all';
  query = '';
  private poll?: Subscription;

  expandedKey: string | null = null;
  detailCache = new Map<string, ZoneAnalyzerPatternDetailResponse>();
  detailLoading = new Set<string>();
  detailError = new Map<string, string>();

  alertSettings: ZoneAnalyzerAlertSettings = loadAnalyzerAlertSettings();
  private seenAlertKeys = loadSeenAlertKeys();
  private prefetchQueue = new Set<string>();
  private prefetchInFlight = 0;
  private readonly prefetchMax = 4;

  ngOnInit(): void {
    this.startPoll();
  }

  ngOnDestroy(): void {
    this.poll?.unsubscribe();
  }

  private startPoll(): void {
    this.poll?.unsubscribe();
    this.poll = interval(12_000)
      .pipe(
        startWith(0),
        // A failed request must not end the poll; keep the last data and recover on the next tick.
        switchMap(() =>
          ((this.viewMode === 'analyzer'
            ? forkJoin({
                analyzer: this.board.zoneAnalyzer(),
                reversal: this.board.reversalScan(),
                gapAnalyzer: this.board.gapAnalyzer(),
                trapFall: this.board.trapFallForming(),
              })
            : forkJoin({
                zones: this.board.openVsZones(),
                analyzer: this.board.zoneAnalyzer().pipe(catchError(() => of(null))),
              })) as Observable<object>
          ).pipe(catchError(() => of(null))),
        ),
      )
      .subscribe({
        next: (payload) => {
          if (!payload) {
            const hasData = this.viewMode === 'analyzer' ? !!this.analyzer : !!this.data;
            if (!hasData) {
              this.error =
                this.viewMode === 'analyzer'
                  ? 'Analyzer unavailable — retrying…'
                  : 'Could not load open vs zones — retrying…';
            }
            this.cdr.markForCheck();
            return;
          }
          if (this.viewMode === 'analyzer') {
            const bundle = payload as {
              analyzer: ZoneStockAnalyzerResponse;
              reversal: ReversalScanResponse;
              gapAnalyzer: GapAnalyzerResponse;
              trapFall: TrapFallFormationResponse;
            };
            this.processAnalyzerAlerts(bundle.analyzer);
            this.processTrapFallAlerts(bundle.trapFall);
            this.analyzer = bundle.analyzer;
            this.reversal = bundle.reversal;
            this.trapFall = bundle.trapFall;
            this.gapAnalyzer = {
              ...bundle.gapAnalyzer,
              playbooks: bundle.gapAnalyzer.playbooks ?? [],
            };
            this.queueWinRatePrefetch(bundle.analyzer);
            this.data = null;
            this.screenerAnalyzer = null;
          } else {
            const bundle = payload as {
              zones: OpenVsZonesBoardResponse;
              analyzer: ZoneStockAnalyzerResponse | null;
            };
            this.data = bundle.zones;
            this.screenerAnalyzer = bundle.analyzer;
            this.analyzer = null;
            this.reversal = null;
            this.trapFall = null;
            this.gapAnalyzer = null;
            this.ensureScreenerSelection();
          }
          this.error = '';
          this.cdr.markForCheck();
        },
      });
  }

  trapFallActionable(): TrapFallFormationRow[] {
    if (!this.trapFall) {
      return [];
    }
    return this.trapFall.rows.filter(
      (r) => r.stage === 'B1Tested' || r.stage === 'EnterShort' || r.stage === 'ApproachB1',
    );
  }

  trapFallStageClass(stage: string): string {
    switch (stage) {
      case 'EnterShort':
        return 'trap-enter';
      case 'B1Tested':
        return 'trap-armed';
      case 'ApproachB1':
        return 'trap-approach';
      default:
        return 'trap-watch';
    }
  }

  openChartFromTrap(row: TrapFallFormationRow): void {
    stashMarketSymbolPick(row.name);
    void this.router.navigate(['/'], { fragment: `/market?symbol=${encodeURIComponent(row.name)}` });
  }

  private processTrapFallAlerts(payload: TrapFallFormationResponse): void {
    if (!this.alertSettings.enabled) {
      return;
    }

    const hot = payload.rows.filter((r) => r.stage === 'B1Tested' || r.stage === 'EnterShort');
    let changed = false;
    for (const row of hot) {
      const key = `${payload.analyzedAt}|trap|${row.name}|${row.stage}`;
      if (this.seenAlertKeys.has(key)) {
        continue;
      }
      this.seenAlertKeys.add(key);
      changed = true;
      fireAnalyzerNotification(
        `Trap forming · ${row.name}`,
        `${row.headline} — ${row.detail}`,
      );
    }
    if (changed) {
      persistSeenAlertKeys(this.seenAlertKeys);
    }
  }

  private processAnalyzerAlerts(payload: ZoneStockAnalyzerResponse): void {
    if (!this.alertSettings.enabled) {
      return;
    }

    const candidates = [...payload.buy, ...payload.sell].filter((r) => {
      if (r.qualityScore < this.alertSettings.minScore) {
        return false;
      }
      if (this.alertSettings.notifyOnBuyList && r.action !== 'Buy') {
        return false;
      }
      if (this.alertSettings.watchSymbols.length) {
        return this.alertSettings.watchSymbols.some(
          (s) => s.toUpperCase() === r.name.toUpperCase(),
        );
      }
      return true;
    });

    let changed = false;
    for (const row of candidates) {
      const key = `${payload.analyzedAt}|${row.name}|${row.patternId}|${row.qualityScore}`;
      if (this.seenAlertKeys.has(key)) {
        continue;
      }
      this.seenAlertKeys.add(key);
      changed = true;
      fireAnalyzerNotification(
        `${row.name} · ${row.grade} (${row.qualityScore})`,
        `${row.headline} — ${row.entryTiming}, risk ${row.riskClass}`,
      );
    }
    if (changed) {
      persistSeenAlertKeys(this.seenAlertKeys);
    }
  }

  async toggleAlerts(): Promise<void> {
    if (!this.alertSettings.enabled) {
      const ok = await ensureNotificationPermission();
      if (!ok) {
        return;
      }
      this.alertSettings.enabled = true;
    } else {
      this.alertSettings.enabled = false;
    }
    saveAnalyzerAlertSettings(this.alertSettings);
    this.cdr.markForCheck();
  }

  toggleWatchSymbol(name: string, event: Event): void {
    event.stopPropagation();
    const u = name.toUpperCase();
    const set = new Set(this.alertSettings.watchSymbols.map((s) => s.toUpperCase()));
    if (set.has(u)) {
      set.delete(u);
    } else {
      set.add(u);
    }
    this.alertSettings.watchSymbols = [...set];
    saveAnalyzerAlertSettings(this.alertSettings);
    this.cdr.markForCheck();
  }

  isWatched(name: string): boolean {
    const u = name.toUpperCase();
    return this.alertSettings.watchSymbols.some((s) => s.toUpperCase() === u);
  }

  setViewMode(mode: ViewMode): void {
    if (this.viewMode === mode) {
      return;
    }
    this.viewMode = mode;
    this.error = '';
    this.data = null;
    this.screenerAnalyzer = null;
    this.analyzer = null;
    this.selectedScreenerRow = null;
    this.reversal = null;
    this.gapAnalyzer = null;
    this.expandedKey = null;
    this.startPoll();
    this.cdr.markForCheck();
  }

  setKind(kind: KindTab): void {
    if (kind === 'options' || kind === 'futures') {
      return;
    }
    this.kind = kind;
    this.ensureScreenerSelection();
    this.cdr.markForCheck();
  }

  setActiveBand(key: OpenVsZoneBandKey): void {
    this.activeBandKey = key;
    this.ensureScreenerSelection();
    this.cdr.markForCheck();
  }

  selectScreenerRow(row: OpenVsZonesRow, event?: Event): void {
    event?.stopPropagation();
    this.selectedScreenerRow = row;
    this.cdr.markForCheck();
  }

  isScreenerRowSelected(row: OpenVsZonesRow): boolean {
    return this.selectedScreenerRow?.name === row.name;
  }

  trackScreenerRow(_index: number, row: OpenVsZonesRow): string {
    return row.name;
  }

  private ensureScreenerSelection(): void {
    const rows = this.rowsForColumn(this.activeBandKey);
    if (!rows.length) {
      this.selectedScreenerRow = null;
      return;
    }
    if (!this.selectedScreenerRow || !rows.some((r) => r.name === this.selectedScreenerRow!.name)) {
      this.selectedScreenerRow = rows[0];
    }
  }

  rowsForActiveBand(): OpenVsZonesRow[] {
    return this.rowsForColumn(this.activeBandKey);
  }

  columnForKey(key: OpenVsZoneBandKey): ZoneColumn | undefined {
    return this.columns.find((c) => c.key === key);
  }

  marketIndexCards(): { label: string; row: OpenVsZonesRow | null }[] {
    if (!this.data) {
      return MARKET_INDEX_TICKERS.map((t) => ({ label: t.label, row: null }));
    }
    return MARKET_INDEX_TICKERS.map((t) => ({
      label: t.label,
      row: this.findIndexRow(t.match),
    }));
  }

  private findIndexRow(match: string): OpenVsZonesRow | null {
    const u = match.toUpperCase();
    return (
      this.data!.indices.find((r) => {
        const n = r.name.toUpperCase();
        return n === u || n.includes(u);
      }) ?? null
    );
  }

  summaryStats(): {
    total: number;
    buying: number;
    selling: number;
    neutral: number;
    breakouts: number;
  } {
    const list = this.screenerList();
    let buying = 0;
    let selling = 0;
    let neutral = 0;
    let breakouts = 0;
    for (const row of list) {
      const mark = (row.mark ?? '').toLowerCase();
      if (mark === 'buying') {
        buying++;
      } else if (mark === 'selling') {
        selling++;
      } else {
        neutral++;
      }
      if (row.openBandKey === 'aboveB2' || row.openAboveB2) {
        breakouts++;
      }
    }
    return { total: list.length, buying, selling, neutral, breakouts };
  }

  changePercent(row: OpenVsZonesRow): number | null {
    if (!row.todayOpen) {
      return null;
    }
    return ((row.last - row.todayOpen) / row.todayOpen) * 100;
  }

  signalBadge(row: OpenVsZonesRow): string {
    const mark = (row.mark ?? '').toLowerCase();
    if (mark === 'buying') {
      return 'BUY';
    }
    if (mark === 'selling') {
      return 'SELL';
    }
    if (row.tightRange) {
      return 'RANGE';
    }
    if (row.openBandKey === 'aboveB2') {
      return 'BREAKOUT';
    }
    return 'NEUTRAL';
  }

  signalBadgeClass(row: OpenVsZonesRow): string {
    return `sig-${this.signalBadge(row).toLowerCase()}`;
  }

  starCountFor(row: OpenVsZonesRow): number {
    const ar = this.analyzerRowForScreener(row.name);
    if (!ar) {
      return 0;
    }
    return this.starCountFromScore(ar.qualityScore);
  }

  starCountFromScore(score: number): number {
    if (score >= 92) {
      return 5;
    }
    if (score >= 84) {
      return 4;
    }
    if (score >= 75) {
      return 3;
    }
    if (score >= 65) {
      return 2;
    }
    if (score >= 55) {
      return 1;
    }
    return 0;
  }

  analyzerRowForScreener(name: string): ZoneStockAnalyzerRow | null {
    if (!this.screenerAnalyzer) {
      return null;
    }
    const u = name.toUpperCase();
    const all = [...this.screenerAnalyzer.buy, ...this.screenerAnalyzer.sell, ...this.screenerAnalyzer.watch];
    return all.find((r) => r.name.toUpperCase() === u) ?? null;
  }

  topMoversScreener(): OpenVsZonesRow[] {
    return [...this.screenerList()]
      .sort((a, b) => Math.abs(this.openDelta(b)) - Math.abs(this.openDelta(a)))
      .slice(0, 8);
  }

  sparklinePath(row: OpenVsZonesRow): string {
    const o = row.todayOpen;
    const l = row.last;
    const mid = (o + l) / 2;
    const pts = [o, mid, l, (o + l + mid) / 3, l];
    const min = Math.min(...pts);
    const max = Math.max(...pts);
    const span = max - min || 1;
    const w = 56;
    const h = 22;
    return pts
      .map((v, i) => {
        const x = (i / (pts.length - 1)) * w;
        const y = h - ((v - min) / span) * h;
        return `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${y.toFixed(1)}`;
      })
      .join(' ');
  }

  private bandKey(row: OpenVsZonesRow): OpenVsZoneBandKey {
    if (row.openBandKey) {
      return row.openBandKey;
    }
    switch (row.openBand) {
      case 'Above B2':
        return 'aboveB2';
      case 'Above B1':
        return 'aboveB1';
      case 'Below S2':
        return 'belowS2';
      case 'Below S1':
        return 'belowS1';
      case 'Between S1–S2':
        return 'betweenS1S2';
      case 'Between S1–B1':
        return 'betweenS1B1';
      default:
        return 'unknown';
    }
  }

  rowsForColumn(key: OpenVsZoneBandKey): OpenVsZonesRow[] {
    const list = this.screenerList();
    const q = this.query.trim().toUpperCase();
    return list
      .filter((row) => this.bandKey(row) === key)
      .filter((row) => !q || row.name.toUpperCase().includes(q))
      .sort((a, b) => a.name.localeCompare(b.name));
  }

  private screenerList(): OpenVsZonesRow[] {
    if (!this.data) {
      return [];
    }
    if (this.kind === 'indices') {
      return this.data.indices;
    }
    if (this.kind === 'stocks') {
      return this.data.stocks;
    }
    if (this.kind === 'options' || this.kind === 'futures') {
      return [];
    }
    return [...this.data.indices, ...this.data.stocks];
  }

  columnCount(key: OpenVsZoneBandKey): number {
    return this.rowsForColumn(key).length;
  }

  reversalTab: 'fade' | 'gap' | 'warn' | 'failed' = 'fade';

  filterReversal(rows: ReversalScanRow[] | undefined): ReversalScanRow[] {
    if (!rows?.length) {
      return [];
    }
    const q = this.query.trim().toUpperCase();
    return rows
      .filter((row) => !q || row.name.toUpperCase().includes(q))
      .sort((a, b) => b.score - a.score || a.name.localeCompare(b.name));
  }

  reversalRowsForTab(): ReversalScanRow[] {
    if (!this.reversal) {
      return [];
    }
    switch (this.reversalTab) {
      case 'gap':
        return this.filterReversal(this.reversal.gapContinuations);
      case 'warn':
        return this.filterReversal(this.reversal.earlyWarnings);
      case 'failed':
        return this.filterReversal(this.reversal.failedMorningOpens);
      default:
        return this.filterReversal(this.reversal.activeFades);
    }
  }

  setReversalTab(tab: 'fade' | 'gap' | 'warn' | 'failed'): void {
    this.reversalTab = tab;
    this.cdr.markForCheck();
  }

  reversalPatternLabel(id: string): string {
    switch (id) {
      case 'MORNING_FADE':
        return 'Gunshot fade';
      case 'GAP_DOWN_CONTINUE':
        return 'Gap ↓ cont.';
      case 'EARLY_WARNING':
        return 'Early fade';
      case 'FAILED_MORNING':
        return 'Failed open';
      default:
        return id;
    }
  }

  openChartFromReversal(row: ReversalScanRow, event?: Event): void {
    event?.stopPropagation();
    stashMarketSymbolPick(row.name);
    void this.router.navigateByUrl('/market');
  }

  filterGapTrades(): GapAnalyzerTradeRow[] {
    if (!this.gapAnalyzer?.trades.length) {
      return [];
    }
    const q = this.query.trim().toUpperCase();
  const list = this.gapAnalyzer.trades.filter(
      (row) => row.liveActionable || row.qualityScore >= 55,
    );
    return list
      .filter((row) => !q || row.name.toUpperCase().includes(q))
      .sort((a, b) => b.qualityScore - a.qualityScore);
  }

  gapClueShort(id: string): string {
    switch (id) {
      case 'GAP_DOWN_AFTER_FAILED_RALLY':
        return 'Failed rally → gap↓';
      case 'GAP_DOWN_AFTER_DISTRIBUTION':
        return 'Distribution → gap↓';
      case 'GAP_DOWN_AFTER_CLOSE_BELOW_S1':
        return 'Weak close → gap↓';
      case 'GAP_UP_AFTER_CLOSE_ABOVE_B1':
        return 'Strong close → gap↑';
      default:
        return 'Gap clue';
    }
  }

  /** API playbooks, or client fallback when backend not yet redeployed. */
  gapPlaybooksView(): GapAnalyzerPlaybookRow[] {
    const fromApi = this.gapAnalyzer?.playbooks ?? [];
    if (fromApi.length >= 4) {
      return fromApi;
    }
    if (!this.gapAnalyzer) {
      return [];
    }
    const featured = this.gapAnalyzer.featured;
    const meta: Record<
      string,
      { title: string; priorRule: string; gapRule: string; tradeRule: string; action: string }
    > = {
      GAP_DOWN_AFTER_FAILED_RALLY: {
        title: 'Failed rally → gap down',
        priorRule: 'Prior: open ≥ B1, close below open & B1',
        gapRule: 'Gap down ≥ 0.35%',
        tradeRule: 'Short · target S2 · stop above session high',
        action: 'Short',
      },
      GAP_DOWN_AFTER_DISTRIBUTION: {
        title: 'Distribution → gap down',
        priorRule: 'Prior: open ≥ B1, close ≤ S1',
        gapRule: 'Gap down ≥ 0.35%',
        tradeRule: 'Short · target S2',
        action: 'Short',
      },
      GAP_DOWN_AFTER_CLOSE_BELOW_S1: {
        title: 'Weak close → gap down',
        priorRule: 'Prior close below S1',
        gapRule: 'Gap down ≥ 0.35%',
        tradeRule: 'Short · target S2',
        action: 'Short',
      },
      GAP_UP_AFTER_CLOSE_ABOVE_B1: {
        title: 'Strong close → gap up',
        priorRule: 'Prior close ≥ B1',
        gapRule: 'Gap up ≥ 0.35%',
        tradeRule: 'Long · target B2',
        action: 'Long',
      },
    };
    const apiByClue = new Map(fromApi.map((p) => [p.clueId, p]));
    return GAP_PLAYBOOK_ROLLOUT.map((entry) => {
      const existing = apiByClue.get(entry.clueId);
      if (existing) {
        return existing;
      }
      const m = meta[entry.clueId];
      const useFeatured = featured.clueId === entry.clueId;
      return {
        clueId: entry.clueId,
        catalogId: entry.id,
        title: m.title,
        priorRule: m.priorRule,
        gapRule: m.gapRule,
        tradeRule: m.tradeRule,
        action: m.action,
        paperAuto: entry.paperAuto,
        backtestWinRatePercent: useFeatured ? featured.backtestWinRatePercent : 0,
        backtestWins: useFeatured ? featured.backtestWins : 0,
        backtestLosses: useFeatured ? featured.backtestLosses : 0,
        totalGapEvents: useFeatured ? featured.totalGapEvents : 0,
        avgContinuationRatePercent: 0,
        symbolsWithEvents: useFeatured ? featured.symbolsWithEvents : 0,
        qualifies: useFeatured ? featured.qualifies : false,
      };
    });
  }

  gapPlaybookBacktestLabel(pb: GapAnalyzerPlaybookRow): string {
    const trades = pb.backtestWins + pb.backtestLosses;
    const cont =
      pb.avgContinuationRatePercent > 0
        ? `${pb.avgContinuationRatePercent.toFixed(0)}% gap-day cont`
        : '';
    if (trades === 0) {
      return cont ? `${cont} · ${pb.totalGapEvents} hits` : pb.totalGapEvents > 0 ? `${pb.totalGapEvents} hits` : 'Loading…';
    }
    const wr = `${pb.backtestWinRatePercent.toFixed(1)}% sim (${pb.backtestWins}W/${pb.backtestLosses}L)`;
    return cont ? `${wr} · ${cont}` : wr;
  }

  openChartFromGap(row: GapAnalyzerTradeRow): void {
    stashMarketSymbolPick(row.name);
    void this.router.navigateByUrl('/market');
  }

  filterAnalyzer(rows: ZoneStockAnalyzerRow[]): ZoneStockAnalyzerRow[] {
    const q = this.query.trim().toUpperCase();
    return rows
      .filter((row) => this.kind === 'all' || (this.kind === 'indices' ? row.isIndex : !row.isIndex))
      .filter((row) => !q || row.name.toUpperCase().includes(q));
  }

  rowKey(row: ZoneStockAnalyzerRow): string {
    return `${row.name}|${row.patternId}`;
  }

  isExpanded(row: ZoneStockAnalyzerRow): boolean {
    return this.expandedKey === this.rowKey(row);
  }

  toggleExpand(row: ZoneStockAnalyzerRow, event: Event): void {
    event.stopPropagation();
    const key = this.rowKey(row);
    if (this.expandedKey === key) {
      this.expandedKey = null;
      this.cdr.markForCheck();
      return;
    }
    this.expandedKey = key;
    void this.loadDetail(row);
    this.cdr.markForCheck();
  }

  private loadDetail(row: ZoneStockAnalyzerRow, silent = false, fromPrefetch = false): void {
    const key = this.rowKey(row);
    if (this.detailCache.has(key) || this.detailLoading.has(key)) {
      return;
    }
    if (row.patternId === 'ZONE_NEUTRAL') {
      return;
    }
    this.detailLoading.add(key);
    if (!silent) {
      this.detailError.delete(key);
    }
    this.board.zoneAnalyzerDetail(row.name, row.patternId).subscribe({
      next: (detail) => {
        this.detailCache.set(key, detail);
        this.detailLoading.delete(key);
        if (fromPrefetch) {
          this.prefetchInFlight = Math.max(0, this.prefetchInFlight - 1);
          this.drainPrefetchQueue();
        }
        this.cdr.markForCheck();
      },
      error: () => {
        this.detailLoading.delete(key);
        if (fromPrefetch) {
          this.prefetchInFlight = Math.max(0, this.prefetchInFlight - 1);
          this.drainPrefetchQueue();
        }
        if (!silent) {
          this.detailError.set(key, 'Backtest stats unavailable');
        }
        this.cdr.markForCheck();
      },
    });
  }

  private queueWinRatePrefetch(payload: ZoneStockAnalyzerResponse): void {
    const ranked = [...payload.buy, ...payload.sell, ...payload.watch]
      .sort((a, b) => b.qualityScore - a.qualityScore)
      .slice(0, 24);
    for (const row of ranked) {
      const key = this.rowKey(row);
      if (this.detailCache.has(key) || this.detailLoading.has(key) || this.prefetchQueue.has(key)) {
        continue;
      }
      if (row.patternId === 'ZONE_NEUTRAL') {
        continue;
      }
      this.prefetchQueue.add(key);
    }
    this.drainPrefetchQueue();
  }

  private drainPrefetchQueue(): void {
    while (this.prefetchInFlight < this.prefetchMax && this.prefetchQueue.size > 0) {
      const key = this.prefetchQueue.values().next().value as string;
      this.prefetchQueue.delete(key);
      const row = this.findRowByKey(key);
      if (!row) {
        continue;
      }
      this.prefetchInFlight++;
      this.loadDetail(row, true, true);
    }
  }

  private findRowByKey(key: string): ZoneStockAnalyzerRow | null {
    if (!this.analyzer) {
      return null;
    }
    const all = [...this.analyzer.buy, ...this.analyzer.sell, ...this.analyzer.watch];
    return all.find((r) => this.rowKey(r) === key) ?? null;
  }

  winRateDisplay(row: ZoneStockAnalyzerRow): string {
    const d = this.detailFor(row);
    if (d) {
      return `${d.winRatePercent.toFixed(0)}%`;
    }
    if (this.isDetailLoading(row)) {
      return '…';
    }
    return '—';
  }

  patternShort(patternId: string): string {
    switch (patternId) {
      case 'ZONE_B1_BREAK_B2':
        return 'B1→B2';
      case 'ZONE_S1_BREAK_S2':
        return 'S1→S2';
      case 'ZONE_S2_BOUNCE_B1':
        return 'S2→B1';
      case 'STOCK_B1_REJECTION_TO_S2':
        return 'B1 rej→S2';
      case 'ZONE_NEUTRAL':
        return 'Range';
      default:
        return patternId.replace(/^ZONE_/, '').replaceAll('_', ' ');
    }
  }

  scoreTierClass(score: number): string {
    if (score >= 90) {
      return 'score-90';
    }
    if (score >= 80) {
      return 'score-80';
    }
    if (score >= 70) {
      return 'score-70';
    }
    return 'score-low';
  }

  regimeToneClass(regime: string): string {
    const r = (regime || '').toLowerCase();
    if (r.includes('strong bull')) {
      return 'regime-strong-bull';
    }
    if (r.includes('bullish')) {
      return 'regime-bull';
    }
    if (r.includes('strong bear')) {
      return 'regime-strong-bear';
    }
    if (r.includes('bearish')) {
      return 'regime-bear';
    }
    return 'regime-neutral';
  }

  detailFor(row: ZoneStockAnalyzerRow): ZoneAnalyzerPatternDetailResponse | null {
    return this.detailCache.get(this.rowKey(row)) ?? null;
  }

  isDetailLoading(row: ZoneStockAnalyzerRow): boolean {
    return this.detailLoading.has(this.rowKey(row));
  }

  detailErr(row: ZoneStockAnalyzerRow): string {
    return this.detailError.get(this.rowKey(row)) ?? '';
  }

  openChartFromOpenVs(row: OpenVsZonesRow): void {
    this.openChartBySymbol(row.name);
  }

  openChartBySymbol(name: string): void {
    stashMarketSymbolPick(name);
    void this.router.navigateByUrl('/market');
  }

  openChartFromAnalyzer(row: ZoneStockAnalyzerRow, event?: Event): void {
    event?.stopPropagation();
    stashMarketSymbolPick(row.name);
    void this.router.navigateByUrl('/market');
  }

  moveClass(row: OpenVsZonesRow): string {
    const m = (row.sessionMove ?? '').toLowerCase();
    if (m.startsWith('rising')) {
      return 'move-up';
    }
    if (m.startsWith('falling')) {
      return 'move-down';
    }
    if (m.startsWith('holding')) {
      return 'move-hold';
    }
    return '';
  }

  openDelta(row: OpenVsZonesRow): number {
    return row.last - row.todayOpen;
  }

  confidenceClass(c: string): string {
    return `conf-${(c || 'low').toLowerCase()}`;
  }

  gradeClass(grade: string): string {
    return `grade-${(grade || 'd').replace('+', 'plus').toLowerCase()}`;
  }

  riskClass(risk: string): string {
    return `risk-${(risk || 'normal').toLowerCase()}`;
  }

  timingClass(timing: string): string {
    const t = (timing || '').toLowerCase().replace(/\s+/g, '-');
    return `timing-${t}`;
  }

  onSearchInput(event: Event): void {
    this.query = (event.target as HTMLInputElement).value;
    this.ensureScreenerSelection();
    this.cdr.markForCheck();
  }
}
