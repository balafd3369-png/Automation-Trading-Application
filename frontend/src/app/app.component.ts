import { DatePipe, DecimalPipe, NgClass, NgComponentOutlet } from '@angular/common';
import { Type } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import {
  AfterViewInit,
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  DestroyRef,
  ElementRef,
  HostListener,
  NgZone,
  OnInit,
  ViewChild,
  inject,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { DomSanitizer, SafeResourceUrl } from '@angular/platform-browser';
import {
  EMPTY,
  Observable,
  Subject,
  catchError,
  debounceTime,
  distinctUntilChanged,
  delay,
  exhaustMap,
  filter,
  finalize,
  interval,
  map,
  merge,
  of,
  startWith,
  switchMap,
  take,
  tap,
  timeout,
} from 'rxjs';
import {
  BoardResponse,
  ChartBar,
  ChartLiveUpdate,
  ChartResponse,
  HistoricalZoneResponse,
  LiveExecutionEvent,
  LiveExecutionSnapshot,
  LiveOrder,
  LiveTrade,
  OptionMarketQuote,
  PaperAgentSnapshot,
  PaperPosition,
  PaperTradeHistoryItem,
  PaperTradeHistoryResponse,
  PaperTradeProposal,
  PressureMark,
  STOCK_B1_REJECTION_STRATEGY,
  SymbolSearchHit,
  SymbolSnapshot,
  TradeHistoryRange,
  ZoneRejectionBacktestResponse,
} from './core/board.models';
import { AuthService } from './core/auth.service';
import { isNseTradingHoliday } from './core/nse-trading-holidays';
import { BoardService } from './core/board.service';
import { environment } from '../environments/environment';
import { MarketBreadthStore } from './core/market-breadth.store';
import {
  MarketSentimentMode,
  marketMomentumBadgeLabel,
  resolveMarketSentimentMode,
} from './core/market-sentiment.util';
import { ChartPersistenceService } from './core/chart-persistence.service';
import { BoardPollStore } from './core/board-poll.store';
import { BrokerSessionStore } from './core/broker-session.store';
import { ChartLiveCoordinator } from './core/chart-live.coordinator';
import { TradingRefreshService } from './core/trading-refresh.service';
import { LiveClockComponent } from './live-clock.component';
import { PaperStrategyFocus, PaperStrategyFocusService } from './core/paper-strategy-focus.service';
import { StrategiesPageStore } from './strategies/strategies-page.store';
import { StrategyRecommendationBridgeService } from './core/strategy-recommendation-bridge.service';
import {
  filterRecommendationsForOptionUnderlying,
  isValidatedOptionContract,
  strategyContractForWorkbench,
  formatStrategyContractSummary,
} from './core/strategy-recommendation-bridge.util';
import { StrategyRecommendationPreviewComponent } from './shared/strategy-recommendation-preview.component';
import { StrategyStructureExecuteService } from './core/strategy-structure-execute.service';
import { canExecuteFullStructure } from './core/strategy-structure-execute.util';
import { formatInr, inrInWords } from './core/indian-amount.util';
import { StrategyStructureExecuteDialogComponent } from './strategy-structure-execute/strategy-structure-execute-dialog.component';
import {
  StrategyLiveRecommendation,
  StrategyRecommendationOptionContract,
} from './core/strategies.models';
import { ManualTradingSnapshot, ManualTransactionType } from './core/manual-trading.models';
import { TradeTicketService } from './core/trade-ticket.service';
import {
  contextFromOption,
  contextFromStock,
  manualExecutionFromAppMode,
  tradeTicketExchange,
} from './core/trade-ticket.util';
import { WatchlistHoverRowComponent } from './shared/watchlist-hover-row.component';
import { OperationsNotificationService } from './core/operations-notification.service';
import { OperationsNotification } from './core/operations.models';
import { TradeTicketModalComponent } from './trade-ticket/trade-ticket-modal.component';
import { InstrumentKind, normalizeInstrumentType } from './core/instrument-type.util';
import { AppOperationsTab } from './core/app-navigation.util';
import { MarketSentimentAmbientComponent } from './market-sentiment-ambient/market-sentiment-ambient.component';
import {
  ChartDrawing,
  IndicatorKind,
  drawingStorageKey,
  chartCandlesTailOnlyChange,
  chartStepMinutes,
  firstChangedCandle,
  filterIntradayToAllowedSession,
  istDate,
  istParts,
  lastTradedSessionDateKey,
  istSessionBucketStart,
  boardDisplayLast,
  rescaleLastTradedSessionToAnchor,
  chartSeriesHasInvalidIntradayBars,
  logChartDatasetPipelineStep,
  mergeChartCandlesStable,
  clampIntradayBarWicks,
  isIstCashSessionOpen,
  isValidIntradayBarTime,
  logIntradayBarReject,
  normalizeChartCandles,
  sanitizeChartCandles,
  sanitizeOptionChartCandles,
  MCX_COMMODITY_SYMBOLS,
  istDateTime,
  bollingerBands,
  extendTrendSegment,
  loadChartIndicatorPrefs,
  movingAverage,
  mapIntradayCandlesToLightweightTimes,
  chartBarSpacingForLogicalSpan,
  chartPlotWidthFromHost,
  type ChartLwTimeMap,
  relativeStrengthIndex,
  saveChartIndicatorPrefs,
  parseDrawings,
  sessionStartBars,
  todayIstDateKey,
} from './core/chart-ui.util';
import {
  buildDefaultLogicalRange,
  clearChartViewport,
  clampLogicalRange,
  isUsableViewportState,
  loadChartViewport,
  saveChartViewport,
  type ChartViewportState,
} from './core/chart-viewport.util';
import {
  assertHistoricalBarsUnchanged,
  isDhanChartSource,
  isPlatformChartSource,
  patchFormingBarFromLtp,
  isChartLivePriceSane,
} from './core/chart-dhan-parity.util';
import {
  emergencyLogBeforeLwSetData,
  emergencyLogBeforeLwUpdate,
  exposeChartIngressDebug,
  snapshotChartIngress,
  type ChartCandleIngressSource,
  type ChartIngressSnapshot,
  type LwCandlePoint,
} from './core/chart-lw-emergency-debug.util';
import {
  syncLiveCandle,
  tone as rowTone,
  isPaperStopLossExit,
  isPaperTargetExit,
  mergePaperPositions,
  paperPositionsFromManual,
  paperRealizedPnlSummary,
  paperPositionCapitalUsed,
  paperTradeCapitalUsed,
  paperTradeEntryPrice,
  paperTradeExitPrice,
  paperTradeStopLoss,
  paperTradeTarget,
  filterCatalogPaperHistoryTrades,
  filterExecutedPaperHistoryTrades,
  shouldReplaceLiveAgent,
  formatPaperHistoryStrategyLabel,
  paperTradeHistoryInIstDateRange,
  tradeHistoryPresetIstWindow,
  istTodayCalendarYmd,
  brokerLoginRejectedMessage,
  brokerOtpSendSucceeded,
  preserveBrokerOtpEntry,
  symbolHasVerifiedQuote,
  symbolIsTradeReady,
  symbolBoardPriceReady,
  symbolPressureRailEligible,
  pressureRailDisplayLast,
  boardSymbolDisplayLast,
  isCatalogPlaceholderPrice,
  normalizeCatalogStrategyId,
  tradeMatchesCatalogStrategy,
} from './core/trading-ui.util';
import {
  historicalSessionLogicalRange,
  isHistoricalZoneResponseCurrent,
  resolveChartZoneLevels,
} from './core/chart-historical-zone.pipeline';
import { formatInstrumentTypeDisplay } from './core/instrument-type.util';
import {
  quoteQualityCssClass,
  quoteQualityLabel,
  quoteQualityShowCheck,
  symbolQuoteFreshness,
} from './core/quote-quality.util';
import {
  buildPaperStrategyTradesUrl,
  parsePaperStrategyFocusFromUrl,
  urlHasPaperStrategyFocus,
} from './core/paper-strategy-navigation.util';
import { mapLiveTradesToHistoryItems } from './core/live-trades-history.util';
import {
  digitPrefixFromQuery,
  equityOptionStrikeStep,
  hasListedOptions,
  isFnoEquityUnderlying,
  parseSymbolSearchQuery,
  resolveOptionSearchUnderlyings,
  roundStrikeToStep,
  strikesMatchingDigitPrefix,
  symbolMatchesStockQuery,
  symbolSearchCatalogTerm,
} from './core/symbol-search.util';
import {
  clearMStockCredentials,
  hasMStockCredentials,
  loadMStockCredentials,
  saveMStockCredentials,
} from './core/broker-credentials.storage';
import {
  APP_THEME_DEFAULT_PRESET_ID,
  APP_THEME_PRESETS,
  AppThemePalette,
  AppThemePresetId,
  AppThemeSelection,
  applyThemePalette,
  CHART_CANDLE_STYLE,
  CHART_TIME_SCALE_DEFAULTS,
  lightweightChartDisplayOptions,
  loadThemeSelection,
  resolveChartSurfaceFromPalette,
  resolveThemePalette,
  saveThemeSelection,
} from './core/app-theme';
import {
  consumeMarketSymbolPick,
  parseRouterUrl,
  persistAppNavigationState,
  readBootNavigationState,
  routerPathForState,
} from './core/app-navigation.util';
import {
  LazyFeatureKey,
  loadLazyFeature,
  prefetchLazyFeaturesOnIdle,
} from './core/app-lazy-features';

const BOOT_NAV = readBootNavigationState();

type UiState = 'loading' | 'ready' | 'error' | 'empty';
type DrawTool = 'none' | 'hline' | 'trend';
type MarketKind = 'stocks' | 'options';
type MarketNavTab = 'dashboard' | 'options';
type OptionSide = 'CE' | 'PE';
/** On Options: index tab shows spot chart; CE/PE strike shows option premium chart. */
type OptionsChartMode = 'underlying' | 'contract';
type CenterView = 'market' | 'trades' | 'strategies' | 'intelligence' | 'manual' | 'operations';
type ExecutionMode = 'paper' | 'live';
type TradePanelTab = 'paper' | 'live' | 'history' | 'agent';
type LiveBookView = 'positions' | 'orders';
type LiveOrderFilter = 'pending' | 'executed' | 'trigger';
const EXECUTION_MODE_KEY = 'twb-execution-mode';

export interface OptionContract {
  underlying: string;
  expiry: string;
  expiryLabel: string;
  strike: number;
  side: OptionSide;
  label: string;
  last?: number;
  changePoints?: number;
  changePercent?: number;
  previousClose?: number;
}

export interface PinnedTab {
  id: string;        // unique key: stock name OR option label
  type: 'stock' | 'option';
  name: string;      // stock name or option underlying
  label: string;     // short display label
  // For options only:
  expiry?: string;
  expiryLabel?: string;
  strike?: number;
  side?: 'CE' | 'PE';
}
type TvChart = {
  addCandlestickSeries(options: Record<string, unknown>): TvCandle;
  addLineSeries(options: Record<string, unknown>): TvLine;
  timeScale(): {
    applyOptions(options: Record<string, unknown>): void;
    fitContent(): void;
    scrollToRealTime(): void;
    setVisibleLogicalRange(range: { from: number; to: number }): void;
    getVisibleLogicalRange(): { from: number; to: number } | null;
    subscribeVisibleLogicalRangeChange(
      handler: (range: { from: number; to: number } | null) => void,
    ): void;
    options?(): { barSpacing?: number };
  };
  subscribeClick(handler: (param: { point?: { x: number; y: number }; time?: number }) => void): void;
  subscribeCrosshairMove(handler: (param: TvCrosshairParam) => void): void;
  removeSeries(series: TvLine): void;
  resize(width: number, height: number): void;
  remove(): void;
  applyOptions?(options: Record<string, unknown>): void;
  priceScale(id?: string): { applyOptions(options: Record<string, unknown>): void };
};
type TvPriceLine = { applyOptions(options: Record<string, unknown>): void };
type TvLine = {
  setData(data: Array<Record<string, unknown>>): void;
};
type TvCrosshairParam = {
  time?: number;
  point?: { x: number; y: number };
  seriesData?: Map<unknown, { time: number; open?: number; high?: number; low?: number; close?: number; value?: number }>;
};
type TvCandle = {
  setData(data: Array<Record<string, unknown>>): void;
  update(bar: Record<string, unknown>): void;
  setMarkers(markers: Array<Record<string, unknown>>): void;
  createPriceLine(options: Record<string, unknown>): TvPriceLine;
  removePriceLine(line: TvPriceLine): void;
  coordinateToPrice(y: number): number | null;
};

@Component({
  selector: 'app-root',
  imports: [
    DecimalPipe,
    DatePipe,
    NgClass,
    FormsModule,
    LiveClockComponent,
    MarketSentimentAmbientComponent,
    RouterLink,
    RouterOutlet,
    TradeTicketModalComponent,
    WatchlistHoverRowComponent,
    StrategyRecommendationPreviewComponent,
    StrategyStructureExecuteDialogComponent,
    NgComponentOutlet,
  ],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent implements OnInit, AfterViewInit {
  private readonly board = inject(BoardService);
  readonly auth = inject(AuthService);
  readonly requireAuth = environment.requireAuth;
  private readonly optionChainPollMs =
    (environment as { optionChainPollMs?: number }).optionChainPollMs ?? 2000;
  private readonly marketBreadth = inject(MarketBreadthStore);
  private readonly chartPersistence = inject(ChartPersistenceService);
  private readonly boardPoll = inject(BoardPollStore);
  private readonly brokerSession = inject(BrokerSessionStore);
  private readonly chartLive = inject(ChartLiveCoordinator);
  private readonly tradingRefresh = inject(TradingRefreshService);
  private readonly strategiesStore = inject(StrategiesPageStore);
  private readonly operationsNotify = inject(OperationsNotificationService);
  private readonly paperStrategyFocus = inject(PaperStrategyFocusService);
  private readonly http = inject(HttpClient);
  private readonly sanitizer = inject(DomSanitizer);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  private readonly tradeTickets = inject(TradeTicketService);
  private readonly strategyOptionBridge = inject(StrategyRecommendationBridgeService);
  private readonly strategyStructureExecute = inject(StrategyStructureExecuteService);
  private readonly cdr = inject(ChangeDetectorRef);
  private readonly ngZone = inject(NgZone);
  private readonly optionChainReload = new Subject<void>();
  private readonly strategyFeedReload = new Subject<void>();
  optionsStrategyRecommendations: StrategyLiveRecommendation[] = [];
  optionsStrategyFeedOpen = false;
  strategyFeedUpdatedAt: string | null = null;
  private readonly strategyRecContractCache = new Map<string, StrategyRecommendationOptionContract>();
  private readonly historyReload = new Subject<void>();
  private readonly zoneBacktestReload = new Subject<void>();
  @ViewChild('chartHost') chartHost?: ElementRef<HTMLDivElement>;
  @ViewChild('brokerHub') brokerHubRef?: ElementRef<HTMLDetailsElement>;
  @ViewChild('symbolSearchInput') symbolSearchInput?: ElementRef<HTMLInputElement>;
  @ViewChild('symbolSearchRoot') symbolSearchRoot?: ElementRef<HTMLElement>;
  @ViewChild('themePickerRoot') themePickerRoot?: ElementRef<HTMLElement>;
  private loadedChartName = '';
  private pendingChartName = '';
  chartBusy = false;
  private tvChart?: TvChart;
  private candleSeries?: TvCandle;
  private zonePriceLines: TvPriceLine[] = [];
  lastChart?: ChartResponse;
  /** REST chart poll when SignalR off (Dhan index history is slow — avoid 2s hammer). */
  private readonly chartHttpRefreshMs = 10_000;
  private readonly chartStreamFullRefreshSec = 90;
  /** True when SignalR is delivering fresh chart ticks (not REST-only). */
  chartStreamReceiving = false;
  private indexChartPrefetchStarted = false;
  private chartPollInFlight = false;
  private chartResize?: ResizeObserver;
  private chartHostIntersection?: IntersectionObserver;
  /** False until chart container intersects the viewport (or market view is left). */
  private chartHostVisible = false;
  private boardSymbolsRev = '';
  private lastRailLayoutKey = '';
  private readonly railLists: {
    selling: SymbolSnapshot[];
    buying: SymbolSnapshot[];
    ranged: SymbolSnapshot[];
  } = { selling: [], buying: [], ranged: [] };
  private lastIndicatorCandleKey = '';
  /** Timestamp of the last full indicator recalculation (ms). Throttled during live ticks. */
  private lastIndicatorCalcMs = 0;
  /** Symbol list / zone layout — excludes live LTP so board polls do not remount the chart. */
  private lastAppliedLayoutKey = '';
  private lastAppliedFeed = '';
  private sessionMarkerKey = '';
  /** Maps broker unix times ↔ contiguous Lightweight Charts times (no overnight diagonals). */
  private chartLwTimeMap: ChartLwTimeMap = { unixToLw: new Map(), lwToUnix: new Map() };
  private optionListRev = '';
  private optionCeCache: OptionContract[] = [];
  private optionPeCache: OptionContract[] = [];
  private chartLoadFrame = 0;
  private trendFrom?: { time: number; value: number };
  private readonly indicatorSeries = new Map<IndicatorKind, TvLine>();
  private bollingerSeries?: { upper: TvLine; middle: TvLine; lower: TvLine };
  private rsiSeries?: TvLine;
  private readonly drawingPriceLines = new Map<string, TvPriceLine>();
  private readonly drawingTrendSeries = new Map<string, TvLine>();
  drawTool: DrawTool = 'none';
  drawingStatus = '';
  drawings: ChartDrawing[] = [];
  selectedDrawingId = '';
  activeIndicators = loadChartIndicatorPrefs();
  crosshairCandle?: { time: string; open: number; high: number; low: number; close: number };
  chartInterval = '5minute';
  /** full = standard chart; max = minimal chrome, largest chart */
  chartViewMode: 'full' | 'max' = 'full';
  chartRefreshPending = false;
  historicalZoneDate = '';
  historicalZone?: HistoricalZoneResponse;
  historicalZoneBusy = false;
  historicalZoneError = '';
  /** True while full-history API is in flight but candles are already on screen. */
  chartFullHistoryPending = false;
  /** Chart was painted from browser/memory cache before the latest network refresh finished. */
  chartPaintedFromCache = false;
  /** Dhan API returned success with zero candles — chart intentionally cleared. */
  chartNoValidData = false;
  /** `chartRequestKey()` for the candles currently on the chart (symbol + interval). */
  private lastAppliedChartKey = '';
  private lastChartIngressSource: ChartCandleIngressSource = 'UNKNOWN';
  /** User (or restored) viewport owns the time scale — do not force default fit on resize/merge. */
  private userChartViewportTouched = false;
  /** Skip persist while we programmatically set logical range. */
  private suppressViewportPersist = false;
  private viewportPersistTimer: ReturnType<typeof setTimeout> | null = null;
  private readonly chartDataCache = new Map<string, ChartResponse>();
  private readonly chartCacheMax = 16;
  /** Background-warmed option chains keyed by `UNDERLYING|yyyy-MM-dd`. */
  private readonly optionChainWarmCache = new Map<string, OptionMarketQuote[]>();
  private readonly optionChainWarmFetchedAt = new Map<string, number>();
  private readonly optionChainWarmCacheMax = 10;
  private static readonly OPTION_CHAIN_WARM_TTL_MS = 90_000;
  private static readonly OPTION_CHAIN_WARM_STORAGE_KEY = 'twb-option-chain-warm';
  private readonly optionChainWarmRestored = this.restoreOptionChainWarm();
  /** ATM ± this many index points (e.g. NIFTY ~25900 → 25400–26400 with 50pt strikes). */
  private static readonly OPTION_CHAIN_SPOT_RADIUS = 500;
  private optionChainPrefetchGeneration = 0;
  readonly timeframes = [
    { id: 'minute', label: '1m', hint: 'Intraday · today (and prior session when broker provides it)' },
    { id: '5minute', label: '5m', hint: 'Intraday · up to ~2 weeks of sessions' },
    { id: '15minute', label: '15m', hint: 'Intraday · multiple sessions' },
    { id: '60minute', label: '1h', hint: 'Intraday · multiple sessions' },
    { id: 'day', label: 'Daily', hint: 'One candle per trading day · months of history' },
  ];

  state: UiState = 'loading';
  errorMessage = '';
  boardData: BoardResponse | null = null;
  selectedName = (BOOT_NAV.selectedSymbol ?? 'NIFTY').toUpperCase();
  selected: SymbolSnapshot | null = null;
  otp = '';
  otpRequested = false;
  brokerLoginUsername = '';
  brokerLoginPassword = '';
  brokerLoginApiKey = '';
  brokerServerApiKeyConfigured = false;
  brokerDhanReferenceConfigured = false;
  brokerDhanReferenceHealthy = false;
  brokerDhanDisplayPrimary = false;
  brokerDhanOnly = false;
  /** False until GET /api/broker/capabilities succeeds (401 must not look like "missing API key"). */
  brokerCapabilitiesLoaded = false;
  brokerEditingCredentials = false;
  brokerBusy = false;
  brokerConnected = false;
  /** When true (default when connected), broker bar shows as compact 1-line strip. */
  brokerBarCollapsed = true;
  pinnedTabs: PinnedTab[] = [];
  private readonly PINNED_TABS_KEY = 'twb-pinned-tabs';
  /** False when m.Stock token exists but REST fundsummary fails (stale OTP). */
  brokerMstockRestValid: boolean | null = null;
  brokerAvailableFunds: number | null = null;
  brokerUtilizedFunds: number | null = null;
  brokerProvider: 'mstock' | 'dhan' = 'mstock';
  brokerDisplayName = 'm.Stock';
  brokerMessage = 'Click Request OTP, then enter the code from your phone.';
  readonly brokerChoices: ReadonlyArray<{
    id: 'mstock';
    name: string;
    mark: string;
    authLabel: string;
    description: string;
  }> = [
    {
      id: 'mstock',
      name: 'm.Stock',
      mark: 'MS',
      authLabel: 'OTP',
      description: 'Daily login: user ID + password → Request OTP → Submit. API key is one-time on the server (not each login).',
    },
  ];
  readonly indexTabs = ['NIFTY', 'SENSEX', 'BANKNIFTY', 'FINNIFTY', 'MIDCPNIFTY'];
  marketKind: MarketKind = BOOT_NAV.marketKind;
  marketNavTab: MarketNavTab = BOOT_NAV.marketNavTab;
  centerView: CenterView = BOOT_NAV.centerView;
  strategyDetailId: string | null = BOOT_NAV.strategyDetailId ?? null;
  operationsTab: AppOperationsTab = BOOT_NAV.operationsTab ?? 'risk';
  fullPageRoute = false;
  /** Full-width routed feature (Select Stock) — keeps titlebar, hides market shell. */
  featureRoute = false;
  private readonly lazyFeatures = new Map<LazyFeatureKey, Type<unknown>>();
  private readonly lazyFeatureLoading = new Set<LazyFeatureKey>();
  pickerOpen = false;
  symbolSearchPanelTop = 0;
  symbolSearchPanelLeft = 0;
  symbolSearchPanelWidth = 400;
  pickerKind: MarketKind = 'stocks';
  pickerQuery = '';
  readonly symbolSearchShortcutHint =
    typeof navigator !== 'undefined' && /Mac|iPhone|iPad/i.test(navigator.userAgent) ? '⌘K' : 'Ctrl+K';
  pickerCatalogHits: SymbolSearchHit[] = [];
  private readonly pickerSearchQuery$ = new Subject<string>();
  optionUnderlying = (BOOT_NAV.optionUnderlying ?? BOOT_NAV.selectedSymbol ?? 'NIFTY').toUpperCase();
  optionExpiry = BOOT_NAV.optionExpiry ?? '';
  optionSide: OptionSide = BOOT_NAV.optionSide === 'PE' ? 'PE' : 'CE';
  openedOption: OptionContract | null = null;
  optionsChartMode: OptionsChartMode =
    BOOT_NAV.marketKind === 'options' && BOOT_NAV.optionsChartMode === 'underlying'
      ? 'underlying'
      : 'contract';
  optionChartError = '';
  optionQuotes = new Map<string, OptionMarketQuote>();
  private readonly optionTicks = new Map<string, { dir: 'up' | 'down'; at: number }>();
  private static readonly OPTION_TICK_FLASH_MS = 1500;
  /** `UNDERLYING|expiry` the current `optionQuotes` belong to. */
  private optionQuotesKey = '';
  /** True while the latest option-chain HTTP request is in flight. */
  optionChainLoading = false;
  paperAgent: PaperAgentSnapshot | null = null;
  zoneBacktest: ZoneRejectionBacktestResponse | null = null;
  zoneBacktestLoading = false;
  zoneBacktestError = '';
  readonly b1RejectionStrategy = STOCK_B1_REJECTION_STRATEGY;
  agentCommand = '';
  agentBusy = false;
  agentError = '';
  tradeTicketGuardMessage = '';
  tradeHistory: PaperTradeHistoryResponse | null = null;
  /** Live manual paper book (ticket / MANUAL desk) merged into TRADES open P&amp;L. */
  manualPaperBook: ManualTradingSnapshot | null = null;
  historyRange: TradeHistoryRange = '1m';
  historyPage = 1;
  readonly historyPageSize = 10;
  historyDetailTradeId: string | null = null;
  historyPnlFilter: 'all' | 'positive' | 'negative' = 'all';
  paperLedgerPage = 1;
  readonly paperLedgerPageSize = 10;
  paperLedgerDetailTradeId: string | null = null;
  paperLedgerPnlFilter: 'all' | 'positive' | 'negative' = 'all';
  paperLedgerStrategyCode: string | null = null;
  /** IST calendar dates `yyyy-MM-dd` — single day when only From is set. */
  historyDateFrom: string | null = null;
  historyDateTo: string | null = null;
  /** Shows calendar pickers when user chose Custom date. */
  historyCustomDateOpen = false;
  historyError = '';
  paperStrategyFilter: string | null = null;
  executionMode: ExecutionMode = BOOT_NAV.tradePanelTab === 'live' ? 'live' : 'paper';
  tradePanelTab: TradePanelTab = BOOT_NAV.tradePanelTab;
  liveAgent: LiveExecutionSnapshot | null = null;
  liveAcknowledgement = '';
  zoneAutoLiveAcknowledgement = '';
  readonly zoneAutoLivePhrase = 'GO LIVE ZONE CSV ON REAL MONEY';
  liveProduct: 'MIS' | 'NRML' = 'MIS';
  liveBusy = false;
  liveError = '';
  liveBookView: LiveBookView = 'positions';
  liveDetailTradeId: string | null = null;
  liveOrderFilter: LiveOrderFilter = 'executed';
  readonly themePresets = APP_THEME_PRESETS;
  themeSelection: AppThemeSelection = { presetId: APP_THEME_DEFAULT_PRESET_ID };
  /** Label shown in the theme menu while hovering a preset (does not change the app theme). */
  themePreviewLabel = '';
  /** Swatch color for the in-menu preview strip while hovering. */
  themeHoverPreviewSwatch = '';
  themePickerOpen = false;
  navNotifications: OperationsNotification[] = [];
  navUnreadCount = 0;
  navNotificationsLoading = false;
  /** From GET /api/platform/features — false disables live trading UI and polls. */
  platformLiveTradingEnabled = false;
  /** Server permission (LiveTrading:Enabled); admins can only flip the switch when true. */
  platformLiveTradingAllowed = false;
  liveToggleBusy = false;
  userMenuPanel: 'main' | 'password' = 'main';
  changePasswordCurrent = '';
  changePasswordNew = '';
  changePasswordBusy = false;
  changePasswordMessage = '';

  ngOnInit(): void {
    exposeChartIngressDebug(window as Window & { __chartIngressLog?: ChartIngressSnapshot[] });
    // ── Startup performance instrumentation ───────────────────────────────────
    performance.mark('twb-ngOnInit');
    this.auth.user$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe(() => this.bumpView());
    this.enforceAuthSession();
    this.http
      .get<{ liveTradingEnabled: boolean; liveTradingAllowed?: boolean }>('/api/platform/features')
      .pipe(
        catchError(() => of({ liveTradingEnabled: false, liveTradingAllowed: false })),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((features) => {
        this.platformLiveTradingEnabled = features.liveTradingEnabled;
        this.platformLiveTradingAllowed = !!features.liveTradingAllowed;
        if (!this.liveTabAvailable() && this.tradePanelTab === 'live') {
          void this.router.navigateByUrl('/trades/paper');
        }
        this.bumpView();
      });

    this.themeSelection = loadThemeSelection();
    this.loadPinnedTabs();
    this.applyAppTheme();
    this.paperStrategyFocus.focus$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((focus) => {
      if (focus) {
        this.applyPaperStrategyFocus(focus);
      } else if (!urlHasPaperStrategyFocus(this.router.url)) {
        this.paperStrategyFilter = null;
      }
      this.bumpView();
    });
    const bootUrl = this.router.url;
    const bootFocusFromUrl = parsePaperStrategyFocusFromUrl(bootUrl);
    if (bootFocusFromUrl) {
      this.paperStrategyFocus.open(bootFocusFromUrl.strategyId, bootFocusFromUrl.query, {
        targetTab: bootFocusFromUrl.targetTab,
        source: bootFocusFromUrl.source,
      });
      this.applyPaperStrategyFocus(bootFocusFromUrl);
    } else {
      const bootFocus = this.paperStrategyFocus.snapshot();
      if (bootFocus) {
        this.applyPaperStrategyFocus(bootFocus);
      }
    }
    this.pendingChartName = this.selectedName;
    this.chartLive.live$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((update) => {
      this.ngZone.runOutsideAngular(() => {
        this.applyChartLiveUpdate(update);
      });
      if (this.selected?.name === update.name) {
        this.selected.last = update.last;
      }
      this.bumpView();
    });
    this.chartLive.status$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((status) => {
      const streaming = status.streaming;
      if (streaming === this.chartStreamReceiving) {
        return;
      }
      this.chartStreamReceiving = streaming;
      this.bumpView();
    });
    this.destroyRef.onDestroy(() => {
      void this.chartLive.disconnect();
    });
    const syncRouteChrome = (url: string) => {
      this.fullPageRoute =
        url.includes('/login') || url.includes('/dashboard') || url.includes('/admin');
      this.featureRoute =
        url.includes('/market/select-stock') || url.includes('/market/zone-map');
      if (!this.fullPageRoute) {
        this.applyNavigationState(parseRouterUrl(url));
        this.enforceAuthSession();
        this.tryStartBoardPoll();
      }
      this.syncPaperStrategyFocusFromUrl(url);
      this.saveNavigationToStorage();
      this.bumpView();
    };
    syncRouteChrome(this.router.url);
    this.router.events
      .pipe(
        filter((event): event is NavigationEnd => event instanceof NavigationEnd),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((event) => syncRouteChrome(event.urlAfterRedirects));

    prefetchLazyFeaturesOnIdle();
    this.syncLazyFeatureLoads();
    this.boardPoll.events$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe((event) => {
      if (event.kind === 'error') {
        if (event.authRequired) {
          this.auth.logout().pipe(take(1)).subscribe(() => void this.router.navigateByUrl('/login'));
          return;
        }
        if (this.state === 'ready' && this.boardData?.symbols.length) {
          return;
        }
        this.state = 'error';
        this.errorMessage = event.message;
        this.bumpView();
        return;
      }
      this.apply(event.data);
    });
    this.tryStartBoardPoll();

    this.operationsNotify
      .startPolling()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((list) => this.operationsNotify.ingest(list));

    interval(20_000)
      .pipe(
        startWith(0),
        switchMap(() =>
          this.board.operationsNotifications(25, false).pipe(catchError(() => of([] as OperationsNotification[]))),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((list) => {
        this.navNotifications = list;
        this.navUnreadCount = list.filter((n) => !n.read).length;
        this.bumpView();
      });

    merge(
      interval(this.chartHttpRefreshMs).pipe(
        // Delay the first poll by 8s so the loadChart fast+full sequence completes first.
        // After 8s the chart is interactive; subsequent polls catch any delta.
        delay(8_000),
        filter(
          () =>
            this.shouldPollChartHttp()
            && !this.chartStreamReceiving,
        ),
      ),
      interval(this.chartStreamFullRefreshSec * 1000).pipe(
        // SignalR path: first full refresh not needed until 90s anyway; no startWith(0).
        filter(
          () =>
            this.shouldPollChartHttp()
            && this.chartStreamReceiving,
        ),
      ),
    )
      .pipe(
        exhaustMap(() => {
          const requestKey = this.chartRequestKey();
          this.chartPollInFlight = true;
          return this.chartRequest(this.pendingChartName, this.chartInterval).pipe(
            map((data) => ({ data, requestKey })),
            catchError(() => EMPTY),
            finalize(() => {
              this.chartPollInFlight = false;
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ data, requestKey }) => {
        if (requestKey !== this.chartRequestKey()) {
          return;
        }
        const prior = this.chartCandlesPriorForMerge();
        const mergedPayload = this.mergeChartPayload(prior, data);
        const remount = this.shouldRemountChart(prior, mergedPayload.candles);
        this.ngZone.runOutsideAngular(() => {
          this.applyChartData(mergedPayload, remount, true, 'MERGE_CHART_PAYLOAD');
        });
        this.rememberChartCache(requestKey, mergedPayload);
      });

    interval(1000)
      .pipe(
        filter(
          () =>
            this.shouldPollChartHost() &&
            isIstCashSessionOpen(Math.floor(Date.now() / 1000)),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(() => {
        if (this.syncActiveChartLiveTick()) {
          this.bumpView();
        }
      });

    merge(interval(this.optionChainPollMs), this.optionChainReload.pipe(startWith(0)))
      .pipe(
        filter(() => this.shouldPollOptionChain()),
        tap(() => {
          this.optionChainLoading = true;
          this.bumpView();
        }),
        switchMap(() => {
          const underlying = this.optionUnderlying;
          const expiry = this.optionExpiry;
          return this.board.optionChain(underlying, expiry).pipe(
            map((quotes) => ({ quotes, underlying, expiry })),
            catchError(() => of({ quotes: [] as OptionMarketQuote[], underlying, expiry })),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe(({ quotes, underlying, expiry }) => {
        this.optionChainLoading = false;
        if (underlying !== this.optionUnderlying || expiry !== this.optionExpiry) {
          return;
        }
        if (quotes.length > 0) {
          this.setOptionQuotesFromMarket(quotes);
          this.rememberOptionChainWarm(underlying, expiry, quotes);
        }
        this.refreshOpenedOptionQuote();
        this.refreshOptionContractRails();
        this.bumpView();
      });

    merge(interval(15_000), this.strategyFeedReload)
      .pipe(
        startWith(0),
        filter(() => this.shouldPollOptionsStrategyFeed()),
        exhaustMap(() =>
          this.board.strategyFeed().pipe(
            catchError(() => EMPTY),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((feed) => {
        this.optionsStrategyRecommendations = filterRecommendationsForOptionUnderlying(
          feed.liveNow,
          this.optionUnderlying,
        );
        this.strategyFeedUpdatedAt = feed.updatedAt;
        for (const rec of this.optionsStrategyRecommendations) {
          this.strategyOptionBridge.resolveContract(rec).subscribe((contract) => {
            this.strategyRecContractCache.set(rec.id, contract);
            this.bumpView();
          });
        }
        this.bumpView();
      });

    merge(interval(4000), this.tradingRefresh.paperAgentRefresh$)
      .pipe(
        startWith(0),
        filter(() => this.shouldPollPaperAgent()),
        exhaustMap(() =>
          this.board.paperAgent().pipe(
            catchError(() => {
              this.agentError =
                'Strategy agent API unavailable (check backend on port 45211). Open positions below use trade history.';
              this.bumpView();
              return EMPTY;
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((snapshot) => {
        if (!this.shouldReplacePaperAgent(snapshot)) {
          return;
        }
        this.paperAgent = snapshot;
        this.agentError = '';
        this.bumpView();
      });

    interval(4000)
      .pipe(
        startWith(0),
        filter(() => this.shouldPollLiveAgent()),
        exhaustMap(() => this.board.liveAgent().pipe(catchError(() => EMPTY))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((snapshot) => {
        if (snapshot.featureEnabled !== this.platformLiveTradingEnabled) {
          this.applyLiveTradingSwitch(snapshot.featureEnabled);
        }
        if (!shouldReplaceLiveAgent(snapshot, this.liveAgent)) {
          return;
        }
        this.liveAgent = snapshot;
        this.bumpView();
      });

    merge(interval(5000), this.historyReload, this.tradingRefresh.paperHistoryRefresh$)
      .pipe(
        startWith(0),
        filter(() => this.centerView === 'trades' && (this.tradePanelTab === 'paper' || this.tradePanelTab === 'history')),
        switchMap(() => {
          const { range, from, to } = this.historyPaperTradesQuery();
          return this.board.paperTrades(range, from, to).pipe(
            catchError(() => {
              this.historyError = 'Trade history is unavailable.';
              return EMPTY;
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((history) => {
        this.tradeHistory = history;
        this.historyError = '';
        this.clampHistoryPage();
        this.clampPaperLedgerPage();
        this.bumpView();
      });

    merge(interval(8_000), this.tradingRefresh.paperHistoryRefresh$)
      .pipe(
        startWith(0),
        filter(() => this.centerView === 'trades' && this.tradePanelTab === 'paper'),
        switchMap(() => this.board.manualTrading('PAPER').pipe(catchError(() => of(null)))),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((manual) => {
        this.manualPaperBook = manual;
        this.bumpView();
      });

    merge(interval(60000), this.zoneBacktestReload)
      .pipe(
        startWith(undefined),
        filter(() => this.tradePanelTab === 'paper' && this.centerView === 'trades'),
        switchMap(() => {
          const name = this.zoneBacktestTargetSymbol();
          if (!name) {
            this.zoneBacktest = null;
            this.zoneBacktestError = '';
            this.zoneBacktestLoading = false;
            return of(null);
          }
          this.zoneBacktestLoading = true;
          this.zoneBacktestError = '';
          return this.board.zoneRejectionBacktest(name).pipe(
            catchError(() => {
              this.zoneBacktestError = `B1→S2 backtest unavailable for ${name}.`;
              return of(null);
            }),
            finalize(() => {
              this.zoneBacktestLoading = false;
            }),
          );
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((data) => {
        this.zoneBacktest = data;
        this.bumpView();
      });

    this.pickerSearchQuery$
      .pipe(
        debounceTime(120),
        distinctUntilChanged(),
        switchMap((q) => {
          const term = symbolSearchCatalogTerm(q);
          if (!term || term.length < 2) {
            return of<SymbolSearchHit[]>([]);
          }
          return this.board.searchSymbols(term).pipe(catchError(() => of<SymbolSearchHit[]>([])));
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((hits) => {
        this.pickerCatalogHits = hits;
        this.bumpView();
      });

    this.loadBrokerCredentialsFromStorage();
    this.refreshBrokerCapabilities();
    this.brokerSession
      .watch()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe((res) => this.applyBrokerSession(res));

    const onKey = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && (event.key.toLowerCase() === 'p' || event.key.toLowerCase() === 'k')) {
        event.preventDefault();
        this.openPicker();
        queueMicrotask(() => this.symbolSearchInput?.nativeElement.focus());
      }
      if (event.key === 'Escape' && this.pickerOpen) {
        this.closePicker(true);
      }
      if (event.key === 'Escape' && this.drawTool !== 'none') {
        this.cancelDrawing();
      }
      const isTyping = event.target instanceof HTMLInputElement || event.target instanceof HTMLTextAreaElement;
      if (!isTyping && (event.key === 'Delete' || event.key === 'Backspace') && this.selectedDrawingId) {
        event.preventDefault();
        this.deleteSelectedDrawing();
      }
    };
    window.addEventListener('keydown', onKey);
    const onResize = () => this.positionSymbolSearchPanel();
    window.addEventListener('resize', onResize);
    this.destroyRef.onDestroy(() => {
      window.removeEventListener('keydown', onKey);
      window.removeEventListener('resize', onResize);
      this.leaveMarketWorkbench();
    });
  }

  userRoleLabel(): string {
    const role = this.auth.user?.role;
    if (role === 'Admin') {
      return 'Admin';
    }
    if (role === 'Trader') {
      return 'Trader';
    }
    if (role === 'Viewer') {
      return 'Viewer';
    }
    return role ?? 'User';
  }

  userDisplayLabel(): string {
    return this.auth.user?.displayName?.trim() || this.auth.user?.email || 'Account';
  }

  openUserProfile(): void {
    const route = this.auth.isAdmin ? '/admin' : '/dashboard';
    void this.router.navigateByUrl(route);
  }

  openUserChangePassword(): void {
    this.userMenuPanel = 'password';
    this.changePasswordMessage = '';
    this.bumpView();
  }

  backUserMenu(): void {
    this.userMenuPanel = 'main';
    this.changePasswordMessage = '';
    this.bumpView();
  }

  submitChangePassword(): void {
    if (this.changePasswordBusy) {
      return;
    }
    const current = this.changePasswordCurrent.trim();
    const next = this.changePasswordNew.trim();
    if (!current || !next) {
      this.changePasswordMessage = 'Enter current and new password.';
      return;
    }
    this.changePasswordBusy = true;
    this.changePasswordMessage = '';
    this.auth
      .changePassword(current, next)
      .pipe(
        catchError((err: HttpErrorResponse) => {
          const body = err.error as { message?: string } | null;
          this.changePasswordMessage = body?.message ?? 'Could not update password.';
          return EMPTY;
        }),
        finalize(() => {
          this.changePasswordBusy = false;
          this.bumpView();
        }),
        take(1),
      )
      .subscribe(() => {
        this.changePasswordMessage = 'Password updated.';
        this.changePasswordCurrent = '';
        this.changePasswordNew = '';
      });
  }

  logoutUser(): void {
    void this.chartLive.disconnect();
    this.auth.logout().pipe(take(1)).subscribe(() => {
      this.brokerConnected = false;
      this.brokerAvailableFunds = null;
      this.brokerUtilizedFunds = null;
      this.otpRequested = false;
      this.otp = '';
      this.brokerMessage = 'Signed out. Log in as Admin, then connect m.Stock with OTP.';
      this.chartStreamReceiving = false;
      void this.router.navigateByUrl('/login');
      this.bumpView();
    });
  }

  private enforceAuthSession(): void {
    if (!environment.requireAuth) {
      return;
    }
    if (this.isAuthShellRoute(this.router.url)) {
      return;
    }
    this.auth
      .ensureSession()
      .pipe(take(1), takeUntilDestroyed(this.destroyRef))
      .subscribe((ok) => {
        if (!ok) {
          void this.router.navigateByUrl('/login');
        }
      });
  }

  /** Avoid /api/board 401 before session token is validated (production requires auth). */
  private tryStartBoardPoll(): void {
    if (this.isAuthShellRoute(this.router.url)) {
      return;
    }
    if (!environment.requireAuth) {
      this.boardPoll.start();
      return;
    }
    this.auth
      .ensureSession()
      .pipe(take(1), takeUntilDestroyed(this.destroyRef))
      .subscribe((ok) => {
        if (!ok) {
          return;
        }
        this.boardPoll.start();
      });
  }

  private isAuthShellRoute(url: string): boolean {
    return url.includes('/login');
  }

  sendAgentCommand(messageOverride?: string): void {
    if (!this.auth.isAdmin) {
      this.agentError = 'Paper agent commands are restricted to platform admins.';
      return;
    }
    const message = (messageOverride ?? this.agentCommand).trim();
    if (!message || this.agentBusy) {
      return;
    }
    this.agentBusy = true;
    this.agentError = '';
    this.board
      .sendPaperAgentCommand(message)
      .pipe(
        catchError(() => {
          this.agentError = 'Paper agent API is unavailable.';
          this.bumpView();
          return EMPTY;
        }),
        finalize(() => {
          this.agentBusy = false;
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((snapshot) => {
        this.paperAgent = snapshot;
        this.agentCommand = '';
        this.historyReload.next();
        this.bumpView();
      });
  }

  setExecutionMode(mode: ExecutionMode): void {
    this.executionMode = mode;
    this.tradePanelTab = mode;
    this.liveError = '';
    localStorage.setItem(EXECUTION_MODE_KEY, mode);
  }

  setTradePanelTab(tab: TradePanelTab): void {
    void this.router.navigateByUrl(`/trades/${tab}`);
  }

  private applyTradePanelSideEffects(tab: TradePanelTab): void {
    if (tab === 'history') {
      this.historyReload.next();
    }
    if (tab === 'paper') {
      const preservePeriod =
        !!this.paperStrategyFocus.snapshot()
        || urlHasPaperStrategyFocus(this.router.url);
      if (!preservePeriod) {
        this.historyRange = 'today';
      }
      this.historyReload.next();
      this.zoneBacktestReload.next();
    }
  }

  private navigateApp(state: ReturnType<typeof parseRouterUrl>): void {
    const path = routerPathForState(state);
    if (this.router.url !== path) {
      void this.router.navigateByUrl(path);
    }
  }

  private navigationStateFromComponent(): ReturnType<typeof parseRouterUrl> {
    return {
      centerView: this.centerView,
      tradePanelTab: this.tradePanelTab,
      marketKind: this.marketKind,
      marketNavTab: this.marketNavTab,
      strategyDetailId: this.strategyDetailId,
      operationsTab: this.operationsTab,
      selectedSymbol: this.selectedName?.trim() ? this.selectedName.toUpperCase() : null,
      optionUnderlying: this.marketKind === 'options' ? this.optionUnderlying.toUpperCase() : null,
      optionExpiry: this.marketKind === 'options' ? this.optionExpiry || null : null,
      optionStrike:
        this.marketKind === 'options' && this.optionsChartMode === 'contract'
          ? (this.openedOption?.strike ?? null)
          : null,
      optionSide: this.marketKind === 'options' ? this.optionSide : null,
      optionsChartMode: this.marketKind === 'options' ? this.optionsChartMode : null,
    };
  }

  private syncNavigationHash(): void {
    if (this.fullPageRoute) {
      return;
    }
    const state = this.navigationStateFromComponent();
    persistAppNavigationState(state);
    this.navigateApp(state);
  }

  private saveNavigationToStorage(): void {
    if (this.fullPageRoute) {
      return;
    }
    persistAppNavigationState(this.navigationStateFromComponent());
  }

  private persistNavigationHash(): void {
    this.syncNavigationHash();
  }

  private shouldPollPaperAgent(): boolean {
    return this.centerView === 'trades' && this.state === 'ready';
  }

  private shouldPollLiveAgent(): boolean {
    return (
      this.centerView === 'trades'
      && this.tradePanelTab === 'live'
      && this.state === 'ready'
      && this.liveTabAvailable()
    );
  }

  private shouldPollOptionChain(): boolean {
    return (
      this.centerView === 'market'
      && this.marketKind === 'options'
      && !!this.optionUnderlying
      && !!this.optionExpiry
    );
  }

  private shouldPollOptionsStrategyFeed(): boolean {
    return this.centerView === 'market' && this.marketKind === 'options';
  }

  strategyRecContract(rec: StrategyLiveRecommendation): StrategyRecommendationOptionContract | undefined {
    return this.strategyRecContractCache.get(rec.id);
  }

  strategyRecContractLabel(rec: StrategyLiveRecommendation): string {
    const contract = this.strategyRecContract(rec);
    if (!contract?.available) {
      return 'Resolving contract…';
    }
    return formatStrategyContractSummary(contract);
  }

  strategyRecReason(rec: StrategyLiveRecommendation): string {
    return rec.whyNow[0] ?? rec.headline;
  }

  openStrategyRecommendationTicket(rec: StrategyLiveRecommendation): void {
    this.strategyOptionBridge.openTradeTicket(rec, manualExecutionFromAppMode(this.executionMode));
    this.bumpView();
  }

  focusStrategyRecommendationOnChain(rec: StrategyLiveRecommendation): void {
    const contract = this.strategyRecContract(rec);
    const workbench = contract ? strategyContractForWorkbench(contract) : null;
    if (!workbench) {
      this.openStrategyRecommendationTicket(rec);
      return;
    }
    if (this.optionUnderlying !== workbench.underlying) {
      this.showOptionsUnderlyingChart(workbench.underlying);
    }
    this.setOptionExpiry(workbench.expiry);
    this.setOptionSide(workbench.side);
    const row = this.makeContract(workbench.underlying, workbench.expiry, workbench.strike, workbench.side);
    this.openOption(row);
    this.bumpView();
  }

  refreshOptionsStrategyFeed(): void {
    this.strategyFeedReload.next();
  }

  canExecuteFullStructureFromWorkbench(rec: StrategyLiveRecommendation): boolean {
    return canExecuteFullStructure(rec, this.strategyRecContract(rec));
  }

  openExecuteFullStructure(rec: StrategyLiveRecommendation): void {
    const contract = this.strategyRecContract(rec);
    if (!contract || !canExecuteFullStructure(rec, contract)) {
      return;
    }
    if (!this.auth.isAdmin) {
      return;
    }
    this.strategyStructureExecute.open(rec, contract);
    this.bumpView();
  }

  private shouldPollChartHost(): boolean {
    return this.centerView === 'market' && this.chartHostVisible && this.state === 'ready';
  }

  private shouldPollChartHttp(): boolean {
    return (
      this.shouldPollChartHost()
      && this.brokerConnected
      && !!this.pendingChartName
      && !!this.candleSeries
      && !this.chartBusy
      && !this.chartPollInFlight
    );
  }

  private leaveMarketWorkbench(): void {
    cancelAnimationFrame(this.chartLoadFrame);
    this.chartLoadFrame = 0;
    this.chartBusy = false;
    this.chartPollInFlight = false;
    this.chartStreamReceiving = false;
    this.chartHostIntersection?.disconnect();
    this.chartHostIntersection = undefined;
    this.chartHostVisible = false;
    if (this.viewportPersistTimer) {
      clearTimeout(this.viewportPersistTimer);
      this.viewportPersistTimer = null;
    }
    void this.chartLive.disconnect();
    this.tvChart?.remove();
    this.tvChart = undefined;
    this.candleSeries = undefined;
    this.zonePriceLines = [];
    this.indicatorSeries.clear();
    this.bollingerSeries = undefined;
    this.rsiSeries = undefined;
    this.drawingPriceLines.clear();
    this.drawingTrendSeries.clear();
    this.chartResize?.disconnect();
    this.chartResize = undefined;
    this.userChartViewportTouched = false;
    this.suppressViewportPersist = false;
    this.loadedChartName = '';
    this.lastChart = undefined;
    this.lastIndicatorCandleKey = '';
    this.sessionMarkerKey = '';
    this.crosshairCandle = undefined;
    this.lastAppliedChartKey = '';
  }

  /** Re-attach chart after Strategies/Trades/etc. destroy the workbench DOM (ViewChild is new). */
  private enterMarketWorkbench(): void {
    this.loadedChartName = '';
    this.chartBusy = false;
    this.chartPollInFlight = false;
    this.chartRefreshPending = false;
    if (this.selected) {
      this.pendingChartName = this.selected.name;
    }
    let attempts = 0;
    const attach = (): void => {
      attempts += 1;
      if (this.centerView !== 'market') {
        return;
      }
      const host = this.chartHost?.nativeElement;
      if (!host) {
        if (attempts < 30) {
          requestAnimationFrame(attach);
        }
        return;
      }
      if (host.clientWidth < 16 || host.clientHeight < 16) {
        if (attempts < 30) {
          requestAnimationFrame(attach);
        }
        return;
      }
      this.setupChartHostVisibility();
      this.hydrateChartFromStorageEarly();
      this.ensureChartLiveWatch();
      this.scheduleChartLoad(true);
      requestAnimationFrame(() => this.scheduleChartLoad(true));
    };
    this.cdr.detectChanges();
    queueMicrotask(() => attach());
  }

  private setupChartHostVisibility(): void {
    const el = this.chartHost?.nativeElement;
    if (!el) {
      this.chartHostVisible = false;
      return;
    }
    if (typeof IntersectionObserver === 'undefined') {
      this.chartHostVisible = el.clientWidth >= 16 && el.clientHeight >= 16;
      return;
    }
    this.chartHostIntersection?.disconnect();
    this.chartHostIntersection = new IntersectionObserver(
      (entries) => {
        const visible = entries.some((entry) => entry.isIntersecting && entry.intersectionRatio > 0);
        if (visible === this.chartHostVisible) {
          return;
        }
        this.chartHostVisible = visible;
        if (visible && this.centerView === 'market') {
          this.scheduleChartLoad();
        }
        this.bumpView();
      },
      { threshold: [0, 0.02, 0.1] },
    );
    this.chartHostIntersection.observe(el);
    const rect = el.getBoundingClientRect();
    const sized = rect.width >= 16 && rect.height >= 16;
    const onScreen = rect.bottom > 0 && rect.top < window.innerHeight;
    this.chartHostVisible =
      this.centerView === 'market' && sized && (onScreen || sized);
  }

  private applyNavigationState(state: ReturnType<typeof parseRouterUrl>): void {
    if (state.centerView !== 'market' && this.centerView === 'market') {
      this.leaveMarketWorkbench();
    }

    this.centerView = state.centerView;
    this.tradePanelTab = state.tradePanelTab;
    this.marketNavTab = state.marketNavTab;
    this.strategyDetailId = state.strategyDetailId;
    this.operationsTab = state.operationsTab ?? 'risk';

    if (state.centerView === 'market') {
      this.marketKind = state.marketKind;
      if (state.marketKind === 'options') {
        this.marketNavTab = 'options';
        if (state.optionUnderlying) {
          this.optionUnderlying = state.optionUnderlying;
        } else if (!this.isIndex(this.selectedName)) {
          this.optionUnderlying = 'NIFTY';
        }
        if (state.optionSide) {
          this.optionSide = state.optionSide;
        }
        if (state.optionExpiry) {
          this.optionExpiry = state.optionExpiry;
        }
        this.optionsChartMode =
          state.optionsChartMode === 'underlying' ? 'underlying' : 'contract';
        this.selectIndex(this.optionUnderlying);
        this.ensureOptionExpiry();
        if (state.optionsChartMode === 'underlying') {
          this.openedOption = null;
        } else if (
          state.optionStrike != null &&
          state.optionStrike > 0 &&
          this.optionExpiry
        ) {
          this.openedOption = this.makeContract(
            this.optionUnderlying,
            this.optionExpiry,
            state.optionStrike,
            state.optionSide ?? this.optionSide,
          );
        } else if (!this.openedOption) {
          this.openedOption = this.atmContract(this.optionUnderlying, this.optionExpiry, this.optionSide);
        }
        this.loadedChartName = '';
        this.requestOptionChainReload();
      } else {
        this.marketNavTab = state.marketNavTab;
        this.openedOption = null;
        this.optionChartError = '';
        this.loadedChartName = '';
        if (state.selectedSymbol) {
          this.selectedName = state.selectedSymbol;
          this.pendingChartName = state.selectedSymbol;
        }
      }
      if (this.selected) {
        this.pendingChartName = this.selected.name;
      } else if (state.selectedSymbol && state.marketKind !== 'options') {
        this.pendingChartName = state.selectedSymbol;
      }
      this.enterMarketWorkbench();
      this.refreshOptionContractRails();
      return;
    }

    if (state.centerView === 'trades') {
      this.tradingRefresh.requestPaperRefresh();
      if (state.tradePanelTab === 'live' && !this.liveTabAvailable()) {
        void this.router.navigateByUrl('/trades/paper');
        return;
      }
      if (state.tradePanelTab === 'paper' || state.tradePanelTab === 'live') {
        this.executionMode = state.tradePanelTab;
        localStorage.setItem(EXECUTION_MODE_KEY, state.tradePanelTab);
      }
      this.applyTradePanelSideEffects(state.tradePanelTab);
    }
    this.syncLazyFeatureLoads();
  }

  lazyFeature(key: LazyFeatureKey): Type<unknown> | null {
    return this.lazyFeatures.get(key) ?? null;
  }

  private ensureLazyFeature(key: LazyFeatureKey): void {
    if (this.lazyFeatures.has(key) || this.lazyFeatureLoading.has(key)) {
      return;
    }
    this.lazyFeatureLoading.add(key);
    void loadLazyFeature(key)
      .then((cmp) => {
        this.lazyFeatures.set(key, cmp);
        this.bumpView();
      })
      .finally(() => this.lazyFeatureLoading.delete(key));
  }

  private syncLazyFeatureLoads(): void {
    if (this.centerView === 'strategies' && !this.strategyDetailId) {
      this.ensureLazyFeature('strategies');
    }
    if (this.centerView === 'strategies' && this.strategyDetailId) {
      this.ensureLazyFeature('strategyCenter');
    }
    if (this.centerView === 'manual') {
      this.ensureLazyFeature('manual');
    }
    if (this.centerView === 'operations') {
      this.ensureLazyFeature('operations');
    }
    if (this.centerView === 'intelligence') {
      this.ensureLazyFeature('intelligence');
    }
    if (this.centerView === 'trades' && this.tradePanelTab === 'history') {
      this.ensureLazyFeature('tradeHistory');
    }
    if (this.centerView === 'trades' && this.tradePanelTab === 'paper' && this.paperStrategyFilter) {
      this.ensureLazyFeature('strategyTradesPanel');
    }
  }

  strategiesShellInputs(): Record<string, unknown> {
    return { active: this.centerView === 'strategies' && !this.strategyDetailId };
  }

  strategyCenterInputs(): Record<string, unknown> {
    return { strategyId: this.strategyDetailId ?? '', active: true };
  }

  operationsSuiteInputs(): Record<string, unknown> {
    return { tab: this.operationsTab, active: true };
  }

  tradeHistoryDashboardInputs(): Record<string, unknown> {
    return {
      trades: this.historyMergedTrades(),
      loading: !this.tradeHistory,
      periodLabel: this.paperTradePeriodLabel(),
      periodKey: this.historyPeriodAnimKey(),
      initialStrategyCanonicalId: this.paperStrategyFilter,
      initialSourceFilter: this.historySourceFilter(),
    };
  }

  strategyTradesPanelInputs(): Record<string, unknown> {
    return {
      strategyId: this.paperStrategyFilter,
      strategyLabel: this.paperStrategyFilterLabel(),
      periodLabel: this.paperTradePeriodLabel(),
      trades: this.paperStrategyTradesList(),
      contextMode: true,
    };
  }

  readonly strategyTradesPanelOutputs = {
    closed: () => this.clearPaperStrategyFocus(),
  };

  zoneBacktestTargetSymbol(): string {
    if (!this.isIndex(this.selectedName)) {
      return this.selectedName;
    }
    const fromDecision = this.paperAgent?.recentDecisions?.find(
      (d) => d.strategy === STOCK_B1_REJECTION_STRATEGY && d.underlying && this.isIndex(d.underlying),
    )?.underlying;
    return fromDecision ?? this.selectedName;
  }

  isB1RejectionStrategy(strategy: string | undefined): boolean {
    return strategy === STOCK_B1_REJECTION_STRATEGY;
  }

  paperTargetTrades(): PaperTradeHistoryItem[] {
    return filterCatalogPaperHistoryTrades(this.tradeHistory?.trades ?? []).filter(
      (trade) => trade.status === 'CLOSED' && isPaperTargetExit(trade.exitReason),
    );
  }

  paperStopLossTrades(): PaperTradeHistoryItem[] {
    return filterCatalogPaperHistoryTrades(this.tradeHistory?.trades ?? []).filter(
      (trade) => trade.status === 'CLOSED' && isPaperStopLossExit(trade.exitReason),
    );
  }

  /** Trade History tab — catalog strategies only (Ten AM, zone board, B1 rejection). */
  historyCatalogTrades(): PaperTradeHistoryItem[] {
    if (this.historyCustomDateOpen && !this.historyDateFrom) {
      return [];
    }
    let items = filterExecutedPaperHistoryTrades(
      filterCatalogPaperHistoryTrades(this.tradeHistory?.trades ?? []),
    );
    if (this.historyDateFilterActive()) {
      const from = this.historyDateFrom!;
      const to = this.historyDateTo || from;
      items = items.filter((t) => paperTradeHistoryInIstDateRange(t, from, to));
    }
    return items.sort((a, b) => {
      const at = Date.parse(a.closedAt ?? a.openedAt ?? a.createdAt ?? '') || 0;
      const bt = Date.parse(b.closedAt ?? b.openedAt ?? b.createdAt ?? '') || 0;
      return bt - at;
    });
  }

  /** Trade History tab — paper catalog rows plus live executions for the selected period. */
  historyMergedTrades(): PaperTradeHistoryItem[] {
    const paper = this.historyCatalogTrades().map((trade) => ({
      ...trade,
      executionSource: trade.executionSource ?? 'PAPER',
    }));
    let live = mapLiveTradesToHistoryItems(this.liveAgent?.trades ?? [], this.liveAgent?.brokerPositions ?? []);
    if (this.historyCustomDateOpen && !this.historyDateFrom) {
      live = [];
    } else if (this.historyDateFilterActive()) {
      const from = this.historyDateFrom!;
      const to = this.historyDateTo || from;
      live = live.filter((trade) => paperTradeHistoryInIstDateRange(trade, from, to));
    } else {
      const { from, to } = tradeHistoryPresetIstWindow(this.historyRange);
      live = live.filter((trade) => paperTradeHistoryInIstDateRange(trade, from, to));
    }
    const merged = [...paper, ...live];
    return merged.sort((a, b) => {
      const at = Date.parse(a.closedAt ?? a.openedAt ?? a.createdAt ?? '') || 0;
      const bt = Date.parse(b.closedAt ?? b.openedAt ?? b.createdAt ?? '') || 0;
      return bt - at;
    });
  }

  historySourceFilter(): 'all' | 'paper' | 'live' {
    const source = this.paperStrategyFocus.snapshot()?.source;
    if (source === 'live' || source === 'paper' || source === 'all') {
      return source;
    }
    return 'all';
  }

  historyCatalogSummary(): {
    closedTrades: number;
    winningTrades: number;
    losingTrades: number;
    openTrades: number;
    realizedPnl: number;
  } {
    const trades = this.historyCatalogTrades();
    const closed = trades.filter((t) => t.status === 'CLOSED');
    return {
      closedTrades: closed.length,
      winningTrades: closed.filter((t) => (t.pnl ?? 0) > 0).length,
      losingTrades: closed.filter((t) => (t.pnl ?? 0) < 0).length,
      openTrades: trades.filter((t) => t.status === 'OPEN').length,
      realizedPnl: closed.reduce((sum, t) => sum + (t.pnl ?? 0), 0),
    };
  }

  historyDateFilterActive(): boolean {
    return !!this.historyDateFrom;
  }

  historyTodayIstYmd(): string {
    return istTodayCalendarYmd();
  }

  openHistoryCustomDate(): void {
    this.historyCustomDateOpen = true;
    this.resetHistoryListState();
    this.bumpView();
    queueMicrotask(() => this.focusHistoryFromDatePicker());
  }

  focusHistoryFromDatePicker(): void {
    const input = document.querySelector<HTMLInputElement>('.history-date-input[data-history-from="1"]');
    if (!input) {
      return;
    }
    input.focus();
    try {
      input.showPicker?.();
    } catch {
      /* showPicker requires a user gesture in some browsers */
    }
  }

  historyDateFilterLabel(): string {
    const from = this.historyDateFrom;
    if (!from) {
      return '';
    }
    const to = this.historyDateTo || from;
    if (to === from) {
      return this.formatHistoryIstDayLabel(from);
    }
    return `${this.formatHistoryIstDayLabel(from)} – ${this.formatHistoryIstDayLabel(to)}`;
  }

  onHistoryDateFromChange(value: string): void {
    this.historyCustomDateOpen = true;
    this.historyDateFrom = value?.trim() || null;
    if (!this.historyDateFrom) {
      this.historyDateTo = null;
    } else if (this.historyDateTo && this.historyDateTo < this.historyDateFrom) {
      this.historyDateTo = this.historyDateFrom;
    }
    this.resetHistoryListState();
    if (this.historyDateFrom) {
      this.historyReload.next();
      this.syncStrategyFocusUrlFromState();
    }
  }

  onHistoryDateToChange(value: string): void {
    this.historyCustomDateOpen = true;
    this.historyDateTo = value?.trim() || null;
    if (this.historyDateFrom && this.historyDateTo && this.historyDateTo < this.historyDateFrom) {
      this.historyDateFrom = this.historyDateTo;
    }
    this.resetHistoryListState();
    if (this.historyDateFrom) {
      this.historyReload.next();
      this.syncStrategyFocusUrlFromState();
    }
  }

  clearHistoryDateFilter(): void {
    this.historyDateFrom = null;
    this.historyDateTo = null;
    this.historyCustomDateOpen = false;
    this.resetHistoryListState();
    this.historyReload.next();
  }

  historyTradeStrategyLabel(trade: PaperTradeHistoryItem): string {
    return formatPaperHistoryStrategyLabel(trade.strategy ?? '');
  }

  private historyPaperTradesQuery(): {
    range: TradeHistoryRange;
    from: string | null;
    to: string | null;
  } {
    if (this.historyDateFrom) {
      return {
        range: '1m',
        from: this.historyDateFrom,
        to: this.historyDateTo || this.historyDateFrom,
      };
    }
    return { range: this.historyRange, from: null, to: null };
  }

  private formatHistoryIstDayLabel(ymd: string): string {
    const [y, m, d] = ymd.split('-').map((part) => Number(part));
    if (!y || !m || !d) {
      return ymd;
    }
    const utc = Date.UTC(y, m - 1, d, 5, 30);
    return new Date(utc).toLocaleDateString('en-IN', {
      day: '2-digit',
      month: 'short',
      year: 'numeric',
      timeZone: 'UTC',
    });
  }

  private resetHistoryListState(): void {
    this.historyPage = 1;
    this.historyDetailTradeId = null;
    this.paperLedgerPage = 1;
    this.paperLedgerDetailTradeId = null;
  }

  /** Paper tab — trades for the selected ledger strategy chip (all strategies when none is selected). */
  paperLedgerTrades(): PaperTradeHistoryItem[] {
    const items = this.paperLedgerTradesAllStrategies();
    const code = this.paperLedgerStrategyCode;
    return code ? items.filter((t) => (t.strategy ?? '') === code) : items;
  }

  paperLedgerStrategyTabs(): { code: string; label: string; trades: number; netPnl: number }[] {
    const groups = new Map<string, { code: string; label: string; trades: number; netPnl: number }>();
    for (const trade of this.paperLedgerTradesAllStrategies()) {
      const code = trade.strategy ?? '';
      let group = groups.get(code);
      if (!group) {
        group = { code, label: this.historyTradeStrategyLabel(trade) || 'Unlabelled', trades: 0, netPnl: 0 };
        groups.set(code, group);
      }
      group.trades++;
      if (trade.status === 'CLOSED') {
        group.netPnl += trade.pnl ?? 0;
      }
    }
    const selected = this.paperLedgerStrategyCode;
    if (selected && !groups.has(selected)) {
      groups.set(selected, {
        code: selected,
        label: formatPaperHistoryStrategyLabel(selected) || selected,
        trades: 0,
        netPnl: 0,
      });
    }
    return [...groups.values()].sort((a, b) => b.trades - a.trades || a.label.localeCompare(b.label));
  }

  paperLedgerSelectedStrategyLabel(): string {
    const code = this.paperLedgerStrategyCode;
    if (!code) return 'All strategies';
    return this.paperLedgerStrategyTabs().find((t) => t.code === code)?.label ?? code;
  }

  setPaperLedgerStrategy(code: string | null): void {
    this.paperLedgerStrategyCode = code;
    this.paperLedgerPage = 1;
    this.paperLedgerDetailTradeId = null;
    this.bumpView();
  }

  readonly formatInr = formatInr;
  readonly inrInWords = inrInWords;

  private paperLedgerTradesAllStrategies(): PaperTradeHistoryItem[] {
    if (this.historyCustomDateOpen && !this.historyDateFrom) {
      return [];
    }
    let items = filterExecutedPaperHistoryTrades([...(this.tradeHistory?.trades ?? [])]);
    if (this.historyDateFilterActive()) {
      const from = this.historyDateFrom!;
      const to = this.historyDateTo || from;
      items = items.filter((t) => paperTradeHistoryInIstDateRange(t, from, to));
    }
    if (this.paperStrategyFilter) {
      items = items.filter((trade) => tradeMatchesCatalogStrategy(trade, this.paperStrategyFilter!));
    }
    return items.sort((a, b) => {
      const at = Date.parse(a.closedAt ?? a.openedAt ?? a.createdAt ?? '') || 0;
      const bt = Date.parse(b.closedAt ?? b.openedAt ?? b.createdAt ?? '') || 0;
      return bt - at;
    });
  }

  paperLedgerSummary(): {
    closedTrades: number;
    winningTrades: number;
    losingTrades: number;
    openTrades: number;
    realizedPnl: number;
  } {
    const trades = this.paperLedgerTrades();
    const closed = trades.filter((t) => t.status === 'CLOSED');
    return {
      closedTrades: closed.length,
      winningTrades: closed.filter((t) => (t.pnl ?? 0) > 0).length,
      losingTrades: closed.filter((t) => (t.pnl ?? 0) < 0).length,
      openTrades: trades.filter((t) => t.status === 'OPEN').length,
      realizedPnl: closed.reduce((sum, t) => sum + (t.pnl ?? 0), 0),
    };
  }

  paperLedgerTradesFiltered(): PaperTradeHistoryItem[] {
    const items = this.paperLedgerTrades();
    if (this.paperLedgerPnlFilter === 'positive') {
      return items.filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) > 0);
    }
    if (this.paperLedgerPnlFilter === 'negative') {
      return items.filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) < 0);
    }
    return items;
  }

  paperLedgerClosedWinners(): PaperTradeHistoryItem[] {
    return this.paperLedgerTrades().filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) > 0);
  }

  paperLedgerClosedLosers(): PaperTradeHistoryItem[] {
    return this.paperLedgerTrades().filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) < 0);
  }

  paperLedgerPositivePnlSum(): number {
    return this.paperLedgerClosedWinners().reduce((sum, t) => sum + (t.pnl ?? 0), 0);
  }

  paperLedgerNegativePnlSum(): number {
    return this.paperLedgerClosedLosers().reduce((sum, t) => sum + (t.pnl ?? 0), 0);
  }

  paperLedgerTradesPage(): PaperTradeHistoryItem[] {
    const start = (this.paperLedgerPage - 1) * this.paperLedgerPageSize;
    return this.paperLedgerTradesFiltered().slice(start, start + this.paperLedgerPageSize);
  }

  paperLedgerPageCount(): number {
    const total = this.paperLedgerTradesFiltered().length;
    return Math.max(1, Math.ceil(total / this.paperLedgerPageSize));
  }

  setPaperLedgerPnlFilter(filter: 'all' | 'positive' | 'negative'): void {
    this.paperLedgerPnlFilter = filter;
    this.paperLedgerPage = 1;
    this.paperLedgerDetailTradeId = null;
    this.bumpView();
  }

  setPaperLedgerPage(page: number): void {
    this.paperLedgerPage = Math.min(Math.max(1, page), this.paperLedgerPageCount());
    this.paperLedgerDetailTradeId = null;
    this.bumpView();
  }

  togglePaperLedgerDetail(tradeId: string): void {
    this.paperLedgerDetailTradeId = this.paperLedgerDetailTradeId === tradeId ? null : tradeId;
    this.bumpView();
  }

  paperLedgerDetailOpen(tradeId: string): boolean {
    return this.paperLedgerDetailTradeId === tradeId;
  }

  private clampPaperLedgerPage(): void {
    this.paperLedgerPage = Math.min(Math.max(1, this.paperLedgerPage), this.paperLedgerPageCount());
  }

  historyCatalogTradesFiltered(): PaperTradeHistoryItem[] {
    const items = this.historyCatalogTrades();
    if (this.historyPnlFilter === 'positive') {
      return items.filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) > 0);
    }
    if (this.historyPnlFilter === 'negative') {
      return items.filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) < 0);
    }
    return items;
  }

  historyCatalogClosedWinners(): PaperTradeHistoryItem[] {
    return this.historyCatalogTrades().filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) > 0);
  }

  historyCatalogClosedLosers(): PaperTradeHistoryItem[] {
    return this.historyCatalogTrades().filter((t) => t.status === 'CLOSED' && (t.pnl ?? 0) < 0);
  }

  historyCatalogPositivePnlSum(): number {
    return this.historyCatalogClosedWinners().reduce((sum, t) => sum + (t.pnl ?? 0), 0);
  }

  historyCatalogNegativePnlSum(): number {
    return this.historyCatalogClosedLosers().reduce((sum, t) => sum + (t.pnl ?? 0), 0);
  }

  private applyPaperStrategyFocus(focus: PaperStrategyFocus): void {
    this.paperStrategyFilter = focus.strategyId;
    const q = focus.query;
    if (q.from) {
      this.historyDateFrom = q.from;
      this.historyDateTo = q.to;
      this.historyCustomDateOpen = true;
    } else {
      this.historyRange = q.range;
      this.historyDateFrom = null;
      this.historyDateTo = null;
      this.historyCustomDateOpen = false;
    }
    this.resetHistoryListState();
    this.centerView = 'trades';
    const tab = focus.targetTab ?? 'history';
    this.tradePanelTab = tab === 'live' ? 'live' : tab;
    if (tab === 'paper') {
      this.executionMode = 'paper';
    } else if (tab === 'live') {
      this.executionMode = 'live';
      localStorage.setItem(EXECUTION_MODE_KEY, 'live');
    }
    this.historyReload.next();
    queueMicrotask(() => {
      const anchorId = tab === 'paper' ? 'paper-strategy-context' : 'trade-history-dashboard';
      document.getElementById(anchorId)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });
  }

  private syncPaperStrategyFocusFromUrl(url: string): void {
    const focus = parsePaperStrategyFocusFromUrl(url);
    if (focus) {
      const current = this.paperStrategyFocus.snapshot();
      if (
        !current
        || current.strategyId !== focus.strategyId
        || JSON.stringify(current.query) !== JSON.stringify(focus.query)
        || current.targetTab !== focus.targetTab
        || current.source !== focus.source
      ) {
        this.paperStrategyFocus.open(focus.strategyId, focus.query, {
          targetTab: focus.targetTab,
          source: focus.source,
        });
      }
      this.applyPaperStrategyFocus(focus);
      return;
    }
    if (!urlHasPaperStrategyFocus(url)) {
      this.paperStrategyFilter = null;
      this.paperStrategyFocus.clear();
    }
  }

  clearPaperStrategyFocus(): void {
    this.paperStrategyFocus.clear();
    this.paperStrategyFilter = null;
    const path = this.tradePanelTab === 'history' ? '/trades/history' : '/trades/paper';
    void this.router.navigateByUrl(path);
  }

  navigateBackToStrategies(): void {
    void this.router.navigateByUrl('/strategies');
  }

  paperStrategyTradesList(): PaperTradeHistoryItem[] {
    return this.paperStrategyFilteredTrades();
  }

  paperStrategyFilteredTrades(): PaperTradeHistoryItem[] {
    const items = this.historyCatalogTrades();
    if (!this.paperStrategyFilter) {
      return items;
    }
    return items.filter((trade) => tradeMatchesCatalogStrategy(trade, this.paperStrategyFilter!));
  }

  paperStrategyInContext(): boolean {
    return !!this.paperStrategyFilter;
  }

  paperStrategyFilterLabel(): string {
    if (!this.paperStrategyFilter) {
      return '';
    }
    return formatPaperHistoryStrategyLabel(this.paperStrategyFilter);
  }

  paperStrategyBadgeLabel(): string {
    const id = this.paperStrategyFilter;
    if (!id) {
      return '';
    }
    const catalogAuto = new Set([
      'bala-10am-high-fade',
      'ten-am-low-break-to-day-open',
      'stock-b1-rejection-to-s2',
    ]);
    if (catalogAuto.has(id)) {
      return 'Paper Auto';
    }
    const zoneCodeMap: Record<string, string> = {
      'zone-b1-break-b2': 'ZONE_B1_BREAK_B2',
      'zone-s1-break-s2': 'ZONE_S1_BREAK_S2',
      'zone-s2-bounce-b1': 'ZONE_S2_BOUNCE_B1',
    };
    const code = zoneCodeMap[id];
    if (!code) {
      return 'Catalog';
    }
    const rows = (this.strategiesStore.snapshotZoneRollout()?.rows ?? []).filter((row) => row.strategyCode === code);
    const autos = rows.filter((row) => row.phase === 'paper_auto');
    if (autos.length) {
      return 'Paper Auto';
    }
    if (rows.some((row) => row.phase === 'monitor')) {
      return 'Monitor Only';
    }
    if (rows.some((row) => row.phase === 'live_blocked')) {
      return 'Live Blocked';
    }
    return 'Catalog';
  }

  paperStrategyUniverseLabel(): string {
    const id = this.paperStrategyFilter;
    if (!id) {
      return '';
    }
    if (id === 'stock-b1-rejection-to-s2') {
      return 'NIFTY · BANKNIFTY · FINNIFTY · SENSEX';
    }
    if (id.startsWith('zone-')) {
      const zoneCodeMap: Record<string, string> = {
        'zone-b1-break-b2': 'ZONE_B1_BREAK_B2',
        'zone-s1-break-s2': 'ZONE_S1_BREAK_S2',
        'zone-s2-bounce-b1': 'ZONE_S2_BOUNCE_B1',
      };
      const code = zoneCodeMap[id];
      const indices = (this.strategiesStore.snapshotZoneRollout()?.rows ?? [])
        .filter((row) => row.strategyCode === code && row.phase === 'paper_auto')
        .map((row) => row.index);
      return indices.length ? indices.join(' · ') : 'Index options';
    }
    return 'Indices · Nifty 50 · options';
  }

  paperTradePeriodLabel(): string {
    if (this.historyDateFilterActive()) {
      return `${this.historyDateFilterLabel()} (IST)`;
    }
    switch (this.historyRange) {
      case 'today':
        return 'Today (IST)';
      case '1w':
        return 'Last 7 days (IST)';
      case '1m':
        return 'Last 1 month';
      default:
        return 'Last 1 month';
    }
  }

  /** Changes when user switches 1D / 1W / 1M / custom — drives overview chart transitions. */
  historyPeriodAnimKey(): string {
    if (this.historyDateFilterActive()) {
      return `custom:${this.historyDateFrom ?? ''}:${this.historyDateTo ?? ''}`;
    }
    return `range:${this.historyRange}`;
  }

  historyCatalogTradesPage(): PaperTradeHistoryItem[] {
    const start = (this.historyPage - 1) * this.historyPageSize;
    return this.historyCatalogTradesFiltered().slice(start, start + this.historyPageSize);
  }

  historyCatalogPageCount(): number {
    const total = this.historyCatalogTradesFiltered().length;
    return Math.max(1, Math.ceil(total / this.historyPageSize));
  }

  setHistoryPnlFilter(filter: 'all' | 'positive' | 'negative'): void {
    this.historyPnlFilter = filter;
    this.resetHistoryListState();
    this.bumpView();
  }

  historyTradeCapital(trade: PaperTradeHistoryItem): number {
    return paperTradeCapitalUsed(trade);
  }

  historyTradeQuantityTotal(trade: PaperTradeHistoryItem): number {
    return (trade.legs ?? []).reduce((sum, leg) => sum + (leg.quantity ?? 0), 0);
  }

  historyTradeQuantityLabel(trade: PaperTradeHistoryItem): string {
    const legs = trade.legs ?? [];
    if (!legs.length) {
      return '—';
    }
    if (legs.length === 1) {
      return String(legs[0].quantity);
    }
    const total = this.historyTradeQuantityTotal(trade);
    return `${total}`;
  }

  historyTradeQuantityTitle(trade: PaperTradeHistoryItem): string {
    const legs = trade.legs ?? [];
    if (!legs.length) {
      return '';
    }
    return legs.map((leg) => `${leg.side} ${leg.symbol} × ${leg.quantity}`).join(' · ');
  }

  setHistoryPage(page: number): void {
    this.historyPage = Math.min(Math.max(1, page), this.historyCatalogPageCount());
    this.historyDetailTradeId = null;
    this.bumpView();
  }

  toggleHistoryDetail(tradeId: string): void {
    this.historyDetailTradeId = this.historyDetailTradeId === tradeId ? null : tradeId;
    this.bumpView();
  }

  historyDetailOpen(tradeId: string): boolean {
    return this.historyDetailTradeId === tradeId;
  }

  private clampHistoryPage(): void {
    this.historyPage = Math.min(Math.max(1, this.historyPage), this.historyCatalogPageCount());
  }

  historyDirectionShort(direction: string): string {
    if (direction === 'BULLISH' || direction === 'LONG') {
      return 'Bull';
    }
    if (direction === 'BEARISH' || direction === 'SHORT') {
      return 'Bear';
    }
    return direction.length > 5 ? direction.slice(0, 5) : direction;
  }

  /** When the position was actually opened (filled); falls back to created for open/closed rows. */
  historyTradeExecutedAt(trade: PaperTradeHistoryItem): string | null {
    if (trade.openedAt) {
      return trade.openedAt;
    }
    if (trade.status === 'OPEN' || trade.status === 'CLOSED') {
      return trade.createdAt;
    }
    return null;
  }

  historyTradeClosedAt(trade: PaperTradeHistoryItem): string | null {
    return trade.closedAt;
  }

  historyTradeHasDetails(trade: PaperTradeHistoryItem): boolean {
    return (
      !!trade.entryReason ||
      !!this.historyTradeExecutedAt(trade) ||
      !!trade.closedAt ||
      trade.legs.length > 0
    );
  }

  historyTradeDurationLabel(trade: PaperTradeHistoryItem): string | null {
    const start = this.historyTradeExecutedAt(trade);
    const end = trade.closedAt;
    if (!start || !end) {
      return null;
    }
    const ms = Date.parse(end) - Date.parse(start);
    if (!Number.isFinite(ms) || ms < 0) {
      return null;
    }
    const mins = Math.round(ms / 60_000);
    if (mins < 60) {
      return `${mins} min`;
    }
    const hours = Math.floor(mins / 60);
    const rem = mins % 60;
    return rem > 0 ? `${hours}h ${rem}m` : `${hours}h`;
  }

  historyTradeEntryFills(trade: PaperTradeHistoryItem): string {
    return trade.legs
      .filter((leg) => leg.entryPrice != null)
      .map(
        (leg) =>
          `${leg.side} ${leg.symbol} × ${leg.quantity} @ ₹${leg.entryPrice!.toFixed(2)}`,
      )
      .join(' · ');
  }

  historyTradeExitFills(trade: PaperTradeHistoryItem): string {
    return trade.legs
      .filter((leg) => leg.exitPrice != null)
      .map(
        (leg) =>
          `${leg.side} ${leg.symbol} × ${leg.quantity} @ ₹${leg.exitPrice!.toFixed(2)}`,
      )
      .join(' · ');
  }

  paperTodayCatalogExits(): PaperTradeHistoryItem[] {
    const seen = new Set<string>();
    const merged: PaperTradeHistoryItem[] = [];
    for (const trade of [...this.paperStopLossTrades(), ...this.paperTargetTrades()]) {
      if (seen.has(trade.id)) {
        continue;
      }
      seen.add(trade.id);
      merged.push(trade);
    }
    return merged.sort((a, b) => {
      const at = Date.parse(this.paperTradeExitAt(a) ?? '') || 0;
      const bt = Date.parse(this.paperTradeExitAt(b) ?? '') || 0;
      return bt - at;
    });
  }

  paperTodayDateLabel(): string {
    return new Intl.DateTimeFormat('en-IN', {
      timeZone: 'Asia/Kolkata',
      day: '2-digit',
      month: 'short',
      year: 'numeric',
    }).format(new Date());
  }

  paperTradeExitAt(trade: PaperTradeHistoryItem): string | null {
    return trade.closedAt ?? trade.createdAt ?? null;
  }

  paperTradeEntryAt(trade: PaperTradeHistoryItem): string | null {
    return trade.openedAt ?? trade.createdAt ?? null;
  }

  paperTradeEntryPrice(trade: PaperTradeHistoryItem): number | null {
    return paperTradeEntryPrice(trade);
  }

  paperTradeExitPrice(trade: PaperTradeHistoryItem): number | null {
    return paperTradeExitPrice(trade);
  }

  paperTradeStopLoss(trade: PaperTradeHistoryItem): number | null {
    return paperTradeStopLoss(trade);
  }

  paperTradeTarget(trade: PaperTradeHistoryItem): number | null {
    return paperTradeTarget(trade);
  }

  paperTradeCapital(trade: PaperTradeHistoryItem): number {
    return paperTradeCapitalUsed(trade);
  }

  paperPositionCapital(position: PaperPosition): number {
    return paperPositionCapitalUsed(position, this.tradeHistory?.trades);
  }

  paperTodayExitCapitalUsed(): number {
    let total = 0;
    for (const trade of [...this.paperStopLossTrades(), ...this.paperTargetTrades()]) {
      total += paperTradeCapitalUsed(trade);
    }
    return total;
  }

  paperProposalCapital(trade: PaperTradeProposal): number {
    if (trade.capitalRequired != null && trade.capitalRequired > 0) {
      return trade.capitalRequired;
    }
    return trade.indicativePrice * trade.quantity;
  }

  /** Trades in the active TRADES → Paper time range (day / week / month / custom IST). */
  private paperTradesInSelectedPeriod(): PaperTradeHistoryItem[] {
    if (this.historyCustomDateOpen && !this.historyDateFrom) {
      return [];
    }
    let items = filterExecutedPaperHistoryTrades(this.tradeHistory?.trades ?? []);
    if (this.historyDateFilterActive()) {
      const from = this.historyDateFrom!;
      const to = this.historyDateTo || from;
      items = items.filter((t) => paperTradeHistoryInIstDateRange(t, from, to));
    } else if (this.historyRange === 'today') {
      const today = istTodayCalendarYmd();
      items = items.filter((t) => paperTradeHistoryInIstDateRange(t, today, today));
    }
    return items;
  }

  paperPeriodClosedCount(): number {
    return this.paperTradesInSelectedPeriod().filter((t) => t.status === 'CLOSED').length;
  }

  paperTodayPnlSummary(): { profit: number; loss: number; net: number } {
    return paperRealizedPnlSummary(this.paperTradesInSelectedPeriod());
  }

  displayPaperTotalPnl(): number {
    if (this.tradeHistory) {
      return this.paperDisplayUnrealizedPnl() + this.paperTodayPnlSummary().net;
    }
    if (this.paperAgent?.totalPnl != null) {
      return this.paperAgent.totalPnl;
    }
    return this.paperDisplayUnrealizedPnl();
  }

  displayPaperRealizedPnl(): number {
    if (this.tradeHistory) {
      return this.paperTodayPnlSummary().net;
    }
    if (this.paperAgent?.realizedPnl != null) {
      return this.paperAgent.realizedPnl;
    }
    return 0;
  }

  /** Closed trades in the selected period when nothing is still open (TRADES → Paper). */
  paperRecentClosedTrades(): PaperTradeHistoryItem[] {
    return this.paperTradesInSelectedPeriod()
      .filter((t) => t.status === 'CLOSED')
      .sort((a, b) => {
        const at = Date.parse(a.closedAt ?? a.createdAt ?? '') || 0;
        const bt = Date.parse(b.closedAt ?? b.createdAt ?? '') || 0;
        return bt - at;
      })
      .slice(0, 8);
  }

  paperDisplayPositions(): PaperPosition[] {
    const manual = paperPositionsFromManual(this.manualPaperBook?.positions ?? []);
    return mergePaperPositions(this.paperAgent?.positions, this.tradeHistory?.trades ?? [], manual);
  }

  paperDisplayPositionsForView(): PaperPosition[] {
    const items = this.paperDisplayPositions();
    if (!this.paperStrategyFilter) {
      return items;
    }
    return items.filter(
      (position) => normalizeCatalogStrategyId(position.strategy) === this.paperStrategyFilter,
    );
  }

  paperDirectionIsUp(direction: string): boolean {
    return direction === 'LONG' || direction === 'BULLISH';
  }

  paperDirectionIsDown(direction: string): boolean {
    return direction === 'SHORT' || direction === 'BEARISH';
  }

  paperDisplayUnrealizedPnl(): number {
    const open = this.paperDisplayPositions();
    const manualOpen = open.filter((p) => normalizeCatalogStrategyId(p.strategy) === 'MANUAL_TRADE');
    if (manualOpen.length > 0) {
      return open.reduce((sum, p) => sum + (p.pnl ?? 0), 0);
    }
    if (this.paperAgent?.performance?.unrealizedPnl != null && (this.paperAgent.positions?.length ?? 0) > 0) {
      return this.paperAgent.performance.unrealizedPnl;
    }
    return open.reduce((sum, p) => sum + (p.pnl ?? 0), 0);
  }

  tradeDetailsPanelTitle(): string {
    switch (this.tradePanelTab) {
      case 'live':
        return 'Live Trading';
      case 'history':
        return 'Trade History';
      case 'agent':
        return 'Agent';
      case 'paper':
        return 'Paper trading';
      default:
        return 'Trade details';
    }
  }

  marketMomentumMode(): MarketSentimentMode {
    return resolveMarketSentimentMode(this.boardData?.counts);
  }

  marketMomentumLabel(): string {
    return marketMomentumBadgeLabel(this.marketMomentumMode());
  }

  themePreviewColor(): string {
    if (this.themeSelection.presetId === 'custom' && this.themeSelection.customBg) {
      return this.themeSelection.customBg;
    }
    const preset = this.themePresets.find((p) => p.id === this.themeSelection.presetId);
    return preset?.preview ?? '#1e1e1e';
  }

  themeCustomColorValue(): string {
    return resolveThemePalette(this.themeSelection).bg;
  }

  isThemePresetActive(id: AppThemePresetId): boolean {
    return this.themeSelection.presetId === id;
  }

  themeCommittedLabel(): string {
    if (this.themeSelection.presetId === 'custom') {
      return 'Custom color';
    }
    const preset = this.themePresets.find((p) => p.id === this.themeSelection.presetId);
    return preset?.label ?? 'Theme';
  }

  themeMenuPreviewBackground(): string {
    if (this.themeHoverPreviewSwatch) {
      return this.themeHoverPreviewSwatch;
    }
    return this.themePreviewColor();
  }

  toggleThemePicker(event: MouseEvent): void {
    event.stopPropagation();
    this.themePickerOpen = !this.themePickerOpen;
    if (!this.themePickerOpen) {
      this.clearThemeMenuHoverPreview();
    }
    this.bumpView();
  }

  closeThemePicker(): void {
    if (!this.themePickerOpen) {
      return;
    }
    this.themePickerOpen = false;
    this.clearThemeMenuHoverPreview();
    this.bumpView();
  }

  selectThemePreset(id: AppThemePresetId): void {
    this.clearThemeMenuHoverPreview();
    this.themeSelection = { presetId: id };
    saveThemeSelection(this.themeSelection);
    this.applyAppTheme();
    this.closeThemePicker();
  }

  onCustomThemeColor(hex: string): void {
    this.clearThemeMenuHoverPreview();
    this.themeSelection = { presetId: 'custom', customBg: hex };
    saveThemeSelection(this.themeSelection);
    this.applyAppTheme();
  }

  onThemePresetHover(id: AppThemePresetId): void {
    const preset = this.themePresets.find((p) => p.id === id);
    this.themePreviewLabel = preset?.label ?? '';
    this.themeHoverPreviewSwatch = preset?.preview ?? '';
  }

  onThemeMenuPointerLeave(): void {
    this.clearThemeMenuHoverPreview();
  }

  private clearThemeMenuHoverPreview(): void {
    this.themePreviewLabel = '';
    this.themeHoverPreviewSwatch = '';
  }

  private applyAppTheme(): void {
    const palette = resolveThemePalette(this.themeSelection);
    applyThemePalette(palette, this.themeSelection.presetId);
    this.syncChartTheme();
  }

  private syncChartTheme(): void {
    const palette = resolveThemePalette(this.themeSelection);
    this.tvChart?.applyOptions?.(lightweightChartDisplayOptions(resolveChartSurfaceFromPalette(palette)));
  }

  canConfirmLive(): boolean {
    return !!this.liveAgent?.featureEnabled
      && !!this.liveAgent?.brokerConnected
      && !!this.liveAgent?.marketSession?.isOpen
      && !!this.liveAgent?.armed
      && !this.liveBusy;
  }

  liveStatusMessage(): string {
    if (!this.liveAgent?.featureEnabled) {
      return 'Live trading is switched off. Turn it on from the top bar first.';
    }
    if (!this.brokerConnected || !this.liveAgent.brokerConnected) {
      return 'Connect your broker before live trading.';
    }
    if (!this.liveAgent.marketSession?.isOpen) {
      const next = this.liveAgent.marketSession?.nextEventAt;
      const nextLabel = next ? ` Next session ${new Date(next).toLocaleString('en-IN', { weekday: 'short', hour: '2-digit', minute: '2-digit', hour12: false, timeZone: 'Asia/Kolkata' })} IST.` : '';
      return `${this.liveAgent.marketSession?.message ?? 'Market is closed.'}${nextLabel}`;
    }
    if (!this.liveAgent.armed) {
      return 'Market is open. Arm live execution before confirming real orders.';
    }
    return this.liveAgent.reconciliationStatus;
  }

  confirmPendingTrade(proposalId: string): void {
    if (this.executionMode === 'paper') {
      this.sendAgentCommand('confirm');
      return;
    }
    if (!this.liveAgent?.featureEnabled) {
      this.liveError = 'Live trading is switched off. Turn it on from the top bar first.';
      return;
    }
    if (!this.brokerConnected || !this.liveAgent.brokerConnected) {
      this.liveError = 'Connect your broker before confirming a live trade.';
      return;
    }
    if (!this.liveAgent.marketSession?.isOpen) {
      this.liveError = this.liveStatusMessage();
      return;
    }
    if (!this.canConfirmLive()) {
      this.liveError = 'Arm live execution before confirming a real-money trade.';
      return;
    }
    this.confirmLive(proposalId);
  }

  armLive(): void {
    if (!this.platformLiveTradingEnabled) {
      this.liveError = 'Live trading is disabled on this server.';
      return;
    }
    if (this.liveBusy) return;
    this.liveBusy = true;
    this.liveError = '';
    this.board.armLive(this.liveAcknowledgement)
      .pipe(
        catchError(() => {
          this.liveError = 'Live agent API is unavailable.';
          return EMPTY;
        }),
        finalize(() => this.liveBusy = false),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((snapshot) => {
        this.liveAgent = snapshot;
        if (snapshot.armed) this.liveAcknowledgement = '';
      });
  }

  disarmLive(): void {
    this.runLiveAction(this.board.disarmLive());
  }

  toggleLiveTrading(): void {
    if (this.liveToggleBusy || !this.platformLiveTradingAllowed) return;
    const enable = !this.platformLiveTradingEnabled;
    if (enable && !window.confirm('Turn ON live trading?\n\nOrders placed in LIVE mode will use REAL MONEY on your broker account.')) {
      return;
    }
    this.liveToggleBusy = true;
    this.board.setLiveTrading(enable)
      .pipe(
        catchError((err) => {
          window.alert(err?.error?.message ?? 'Could not change live trading. Check you are signed in as admin.');
          return EMPTY;
        }),
        finalize(() => {
          this.liveToggleBusy = false;
          this.bumpView();
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => this.applyLiveTradingSwitch(result.enabled));
  }

  /** Live tab stays open while the switch is off so open live positions can still be watched and exited. */
  liveTabAvailable(): boolean {
    return this.auth.isAdmin && (this.platformLiveTradingAllowed || this.platformLiveTradingEnabled);
  }

  killSwitch(): void {
    if (this.liveToggleBusy || !this.platformLiveTradingAllowed) return;
    if (!window.confirm('KILL SWITCH\n\nThis turns live trading OFF and sends exit orders for ALL open live strategy trades.\n\nContinue?')) {
      return;
    }
    this.liveToggleBusy = true;
    this.board.liveKillSwitch()
      .pipe(
        catchError((err) => {
          window.alert(err?.error?.message ?? 'Kill switch request failed. Check positions directly in m.Stock.');
          return EMPTY;
        }),
        finalize(() => {
          this.liveToggleBusy = false;
          this.bumpView();
        }),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((result) => {
        this.applyLiveTradingSwitch(result.enabled);
        window.alert(result.message);
      });
  }

  private applyLiveTradingSwitch(enabled: boolean): void {
    this.platformLiveTradingEnabled = enabled;
    if (!enabled && this.liveAgent) {
      this.liveAgent = { ...this.liveAgent, featureEnabled: false, armed: false, zoneAutoLiveArmed: false };
    }
    this.bumpView();
  }

  armZoneAutoLive(): void {
    if (!this.platformLiveTradingEnabled) {
      this.liveError = 'Live trading is disabled on this server.';
      return;
    }
    if (this.liveBusy) return;
    this.liveBusy = true;
    this.liveError = '';
    this.board.armZoneAutoLive(this.zoneAutoLiveAcknowledgement, this.liveProduct)
      .pipe(
        catchError(() => {
          this.liveError = 'Zone go-live API is unavailable.';
          return EMPTY;
        }),
        finalize(() => this.liveBusy = false),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((snapshot) => {
        this.liveAgent = snapshot;
        if (snapshot.zoneAutoLiveArmed) this.zoneAutoLiveAcknowledgement = '';
      });
  }

  canArmZoneAutoLive(): boolean {
    return !!this.liveAgent?.featureEnabled
      && !!this.liveAgent?.brokerConnected
      && !!this.liveAgent?.marketSession?.isOpen
      && !this.liveAgent?.zoneAutoLiveArmed
      && this.zoneAutoLiveAcknowledgement.trim() === this.zoneAutoLivePhrase
      && !this.liveBusy;
  }

  confirmLive(proposalId: string): void {
    this.runLiveAction(this.board.confirmLive(proposalId, this.liveProduct));
  }

  exitLive(tradeId: string): void {
    this.runLiveAction(this.board.exitLive(tradeId));
  }

  handleLiveEod(tradeId: string, action: 'HOLD' | 'EXIT'): void {
    this.runLiveAction(this.board.liveEod(tradeId, action));
  }

  private runLiveAction(request: Observable<LiveExecutionSnapshot>): void {
    if (this.liveBusy) return;
    this.liveBusy = true;
    this.liveError = '';
    request
      .pipe(
        catchError(() => {
          this.liveError = 'Live broker action failed. Check broker status before retrying.';
          return EMPTY;
        }),
        finalize(() => this.liveBusy = false),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe((snapshot) => this.liveAgent = snapshot);
  }

  /** In-page OTP bar only while disconnected; when connected use top-bar Broker menu (more chart height). */
  /** OTP and connect UI live only in the title-bar Broker panel — no duplicate strip above the status bar. */
  showBrokerConnectionBar(): boolean {
    return false;
  }

  toggleBrokerBarCollapse(): void {
    this.brokerBarCollapsed = !this.brokerBarCollapsed;
  }

  brokerMstockSessionStale(): boolean {
    return this.brokerConnected && this.brokerMstockRestValid === false;
  }

  brokerHubTriggerLabel(): string {
    if (!this.auth.isAdmin) {
      return this.brokerConnected ? 'Live feed' : 'Market feed';
    }
    if (this.brokerConnected) {
      return this.brokerShortName();
    }
    return 'Broker';
  }

  canManagePlatformBroker(): boolean {
    return this.auth.isAdmin;
  }

  /** Admin checklist on Dashboard/Stocks when shared feed is still demo or broker disconnected. */
  showAdminMarketFeedSetup(): boolean {
    return false;
  }

  private readonly ADMIN_FEED_DISMISS_KEY = 'twb-admin-feed-setup-dismissed';

  private isAdminFeedSetupDismissedToday(): boolean {
    try {
      const val = localStorage.getItem(this.ADMIN_FEED_DISMISS_KEY);
      if (!val) return false;
      // Reset each calendar day
      const today = new Date().toISOString().slice(0, 10);
      return val === today;
    } catch {
      return false;
    }
  }

  dismissAdminFeedSetup(): void {
    try {
      const today = new Date().toISOString().slice(0, 10);
      localStorage.setItem(this.ADMIN_FEED_DISMISS_KEY, today);
    } catch { /* ignore */ }
  }

  private loadPinnedTabs(): void {
    try {
      const raw = localStorage.getItem(this.PINNED_TABS_KEY);
      if (!raw) return;
      const parsed: unknown = JSON.parse(raw);
      if (Array.isArray(parsed)) {
        this.pinnedTabs = parsed as PinnedTab[];
      }
    } catch { /* ignore */ }
  }

  private savePinnedTabs(): void {
    try {
      localStorage.setItem(this.PINNED_TABS_KEY, JSON.stringify(this.pinnedTabs));
    } catch { /* ignore */ }
  }

  isPinned(id: string): boolean {
    return this.pinnedTabs.some((t) => t.id === id);
  }

  pinCurrentTab(): void {
    if (this.pinnedTabs.length >= 10) return;
    if (this.marketKind === 'options' && this.openedOption) {
      const opt = this.openedOption;
      const id = opt.label;
      if (this.isPinned(id)) return;
      const shortLabel = `${opt.underlying} ${opt.strike}${opt.side}`;
      this.pinnedTabs = [
        ...this.pinnedTabs,
        {
          id,
          type: 'option',
          name: opt.underlying,
          label: shortLabel,
          expiry: opt.expiry,
          expiryLabel: opt.expiryLabel,
          strike: opt.strike,
          side: opt.side,
        } as PinnedTab,
      ];
    } else if (this.selected && !this.isIndex(this.selected.name) && this.marketKind === 'stocks') {
      const id = this.selected.name;
      if (this.isPinned(id)) return;
      this.pinnedTabs = [
        ...this.pinnedTabs,
        { id, type: 'stock', name: this.selected.name, label: this.selected.name } as PinnedTab,
      ];
    } else {
      return;
    }
    this.savePinnedTabs();
    this.bumpView();
  }

  unpinTab(id: string, event: MouseEvent): void {
    event.stopPropagation();
    this.pinnedTabs = this.pinnedTabs.filter((t) => t.id !== id);
    this.savePinnedTabs();
    this.bumpView();
  }

  selectPinnedTab(tab: PinnedTab): void {
    if (tab.type === 'stock') {
      this.openStock({ name: tab.name });
    } else {
      if (this.marketKind !== 'options') {
        this.marketKind = 'options';
      }
      this.optionUnderlying = tab.name;
      this.ensureOptionExpiry();
      const expiry = tab.expiry ?? this.optionExpiry;
      const contract = this.makeContract(
        tab.name,
        expiry,
        tab.strike ?? 0,
        (tab.side ?? 'CE') as 'CE' | 'PE',
      );
      this.openOption(contract);
    }
  }

  goToPlatformLogin(): void {
    void this.router.navigateByUrl('/login');
  }

  @HostListener('document:pointerdown', ['$event'])
  onDocumentPointerDown(event: PointerEvent): void {
    const target = event.target;
    if (!(target instanceof Node)) {
      return;
    }

    const hub = this.brokerHubRef?.nativeElement;
    if (hub?.open && !hub.contains(target)) {
      this.closeBrokerHub();
    }

    const themeRoot = this.themePickerRoot?.nativeElement;
    if (this.themePickerOpen && themeRoot && !themeRoot.contains(target)) {
      this.closeThemePicker();
    }
  }

  @HostListener('document:keydown.escape')
  onDocumentEscape(): void {
    this.closeThemePicker();
  }

  closeBrokerHub(): void {
    const hub = this.brokerHubRef?.nativeElement;
    if (hub?.open) {
      hub.open = false;
    }
  }

  openBrokerHubForLogin(): void {
    const hub = this.brokerHubRef?.nativeElement;
    if (hub) {
      hub.open = true;
    }
  }

  brokerHasSavedCredentials(): boolean {
    return hasMStockCredentials();
  }

  loadBrokerCredentialsFromStorage(): void {
    const saved = loadMStockCredentials();
    if (!saved) {
      return;
    }
    this.brokerLoginUsername = saved.username;
    this.brokerLoginPassword = saved.password;
    this.brokerLoginApiKey = saved.apiKey ?? '';
    this.brokerEditingCredentials = false;
    if (!this.brokerConnected) {
      this.brokerMessage = `Saved login for ${saved.username}. Click Request OTP when you need to reconnect.`;
    }
  }

  startBrokerCredentialEdit(): void {
    this.brokerEditingCredentials = true;
    this.otpRequested = false;
    this.otp = '';
    this.brokerMessage = 'Enter your m.Stock user ID and password, then Request OTP.';
    this.bumpView();
  }

  forgetBrokerSavedLogin(): void {
    clearMStockCredentials();
    this.brokerLoginUsername = '';
    this.brokerLoginPassword = '';
    this.brokerLoginApiKey = '';
    this.brokerEditingCredentials = true;
    this.otpRequested = false;
    this.otp = '';
    this.brokerMessage = 'Saved login removed from this device. Enter credentials to connect again.';
    this.bumpView();
  }

  refreshBrokerCapabilities(): void {
    this.http
      .get<{
        apiKeyConfigured?: boolean;
        dhanReferenceConfigured?: boolean;
        dhanReferenceHealthy?: boolean;
        dhanDisplayPrimary?: boolean;
        dhanOnly?: boolean;
        brokerConnected?: boolean;
        brokerProvider?: string | null;
        mstockOtp?: boolean;
      }>('/api/broker/capabilities')
      .pipe(catchError(() => of(null)))
      .subscribe((cap) => {
        if (cap === null) {
          this.brokerCapabilitiesLoaded = false;
        } else {
          this.brokerCapabilitiesLoaded = true;
          this.brokerServerApiKeyConfigured = !!cap.apiKeyConfigured;
          this.brokerDhanReferenceConfigured = !!cap.dhanReferenceConfigured;
          this.brokerDhanReferenceHealthy = !!cap.dhanReferenceHealthy;
          this.brokerDhanDisplayPrimary = !!cap.dhanDisplayPrimary;
          this.brokerDhanOnly = !!cap.dhanOnly;
          if (cap.dhanOnly) {
            this.brokerDhanDisplayPrimary = true;
            this.brokerProvider = 'dhan';
            this.brokerDisplayName = 'Dhan';
            if (cap.brokerConnected) {
              this.brokerConnected = true;
              this.brokerMessage = 'Dhan · prices, charts, and orders (server token).';
            } else {
              this.brokerConnected = false;
              this.brokerMessage =
                'Set Dhan__ClientId and Dhan__AccessToken on the backend, then restart.';
            }
            this.brokerSession.refresh();
          }
        }
        this.bumpView();
      });
  }

  brokerNeedsApiKeyInUi(): boolean {
    if (!this.brokerCapabilitiesLoaded) {
      return false;
    }
    return !this.brokerServerApiKeyConfigured && !this.brokerLoginApiKey.trim();
  }

  brokerIsLoginError(): boolean {
    return brokerLoginRejectedMessage(this.brokerMessage);
  }

  private brokerOtpSendCredentials(): { username: string; password: string; apiKey?: string } | null {
    if (this.brokerHasSavedCredentials() && !this.brokerEditingCredentials) {
      const saved = loadMStockCredentials();
      if (saved) {
        return {
          username: saved.username,
          password: saved.password,
          apiKey: saved.apiKey,
        };
      }
    }
    const username = this.brokerLoginUsername.trim();
    const password = this.brokerLoginPassword;
    const apiKey = this.brokerLoginApiKey.trim();
    if (!username || !password) {
      return null;
    }
    return { username, password, apiKey: apiKey || undefined };
  }

  private resolveBrokerApiKeyForRequest(credentials: { apiKey?: string }): string | undefined {
    const key = credentials.apiKey?.trim();
    if (key) {
      return key;
    }
    if (this.brokerServerApiKeyConfigured) {
      return undefined;
    }
    return undefined;
  }

  private persistBrokerCredentialsAfterLogin(): void {
    const username = this.brokerLoginUsername.trim();
    const password = this.brokerLoginPassword;
    const apiKey = this.brokerLoginApiKey.trim();
    if (username && password) {
      saveMStockCredentials(username, password, apiKey || undefined);
      this.brokerEditingCredentials = false;
      return;
    }
    if (this.brokerHasSavedCredentials()) {
      this.brokerEditingCredentials = false;
    }
  }

  brokerHubStatusClass(): 'live' | 'busy' | 'off' {
    if (this.brokerBusy) {
      return 'busy';
    }
    return this.brokerConnected ? 'live' : 'off';
  }

  isBrokerChoiceActive(id: 'mstock'): boolean {
    return this.brokerProvider === id;
  }

  isBrokerChoiceConnected(id: 'mstock'): boolean {
    return this.brokerConnected && this.brokerProvider === id;
  }

  chooseBroker(id: 'mstock'): void {
    if (this.brokerConnected) {
      return;
    }
    this.brokerProvider = id;
    this.onBrokerProviderChange();
    this.bumpView();
  }

  disconnectBroker(openOtpAfter = false): void {
    if (!this.canManagePlatformBroker()) {
      this.brokerMessage = 'Sign in as platform Admin to disconnect m.Stock.';
      this.bumpView();
      return;
    }
    if (this.brokerDhanOnly) {
      return;
    }
    if (this.brokerBusy) {
      return;
    }
    this.brokerBusy = true;
    this.http.post<{ status?: string; message?: string }>('/api/broker/session/clear', {}).subscribe({
      next: (res) => {
        this.brokerBusy = false;
        this.brokerConnected = false;
        this.brokerMstockRestValid = null;
        this.brokerAvailableFunds = null;
        this.brokerUtilizedFunds = null;
        this.otpRequested = false;
        this.otp = '';
        this.brokerMessage = res.message || 'Disconnected. Request OTP to connect again.';
        this.onBrokerProviderChange();
        this.brokerSession.refresh();
        this.refreshBrokerCapabilities();
        this.boardPoll.retry();
        if (openOtpAfter) {
          this.openBrokerHubForLogin();
        }
        this.bumpView();
      },
      error: () => {
        this.brokerBusy = false;
        this.brokerMessage = 'Could not disconnect. Confirm platform Admin login and try again.';
      },
    });
  }

  /** Admin testing: drop stale m.Stock token and open OTP reconnect flow. */
  reconnectMstockBroker(): void {
    if (!this.canManagePlatformBroker()) {
      this.goToPlatformLogin();
      return;
    }
    if (this.brokerConnected || this.brokerMstockSessionStale()) {
      this.disconnectBroker(true);
      return;
    }
    this.openBrokerHubForLogin();
    this.brokerMessage = 'Enter m.Stock credentials, Request OTP, then Submit.';
    this.bumpView();
  }

  private brokerShortName(): string {
    return 'm.Stock';
  }

  showTradeDetails(): void {
    void this.router.navigateByUrl(
      routerPathForState({ ...this.navigationStateFromComponent(), centerView: 'trades' }),
    );
  }

  showStrategies(): void {
    void this.router.navigateByUrl('/strategies');
  }

  showManualTrading(): void {
    void this.router.navigateByUrl('/manual');
  }

  showOperations(): void {
    void this.router.navigateByUrl(
      routerPathForState({ ...this.navigationStateFromComponent(), centerView: 'operations' }),
    );
  }

  openOperationsAlerts(): void {
    this.operationsTab = 'notifications';
    void this.router.navigateByUrl(
      routerPathForState({
        ...this.navigationStateFromComponent(),
        centerView: 'operations',
        operationsTab: 'notifications',
      }),
    );
    this.bumpView();
  }

  onUserHubToggle(event: Event): void {
    const details = event.target as HTMLDetailsElement;
    if (!details.open) {
      this.userMenuPanel = 'main';
      this.changePasswordMessage = '';
    }
    this.bumpView();
  }

  onNotificationHubToggle(event: Event): void {
    const details = event.target as HTMLDetailsElement;
    if (details.open) {
      this.refreshNavNotifications();
    }
  }

  refreshNavNotifications(): void {
    this.navNotificationsLoading = true;
    this.bumpView();
    this.board
      .operationsNotifications(25, false)
      .pipe(
        catchError(() => of([] as OperationsNotification[])),
        take(1),
        finalize(() => {
          this.navNotificationsLoading = false;
          this.bumpView();
        }),
      )
      .subscribe((list) => {
        this.navNotifications = list;
        this.navUnreadCount = list.filter((n) => !n.read).length;
        this.bumpView();
      });
  }

  openNotification(note: OperationsNotification): void {
    if (!note.read) {
      void this.board.markOperationsNotificationRead(note.id).subscribe(() => {
        note.read = true;
        this.navUnreadCount = this.navNotifications.filter((n) => !n.read).length;
        this.bumpView();
      });
    }
    this.openOperationsAlerts();
  }

  notificationSeverityClass(severity: string): string {
    const s = (severity || '').toLowerCase();
    if (s.includes('critical') || s.includes('error') || s === 'high') {
      return 'sev-high';
    }
    if (s.includes('warn') || s === 'medium') {
      return 'sev-warn';
    }
    return 'sev-info';
  }

  navUnreadBadgeLabel(): string {
    return this.navUnreadCount > 99 ? '99+' : String(this.navUnreadCount);
  }

  clearAllNavNotifications(): void {
    this.board.markAllOperationsNotificationsRead().pipe(take(1)).subscribe(() => {
      this.navNotifications = this.navNotifications.map((n) => ({ ...n, read: true }));
      this.navUnreadCount = 0;
      this.bumpView();
    });
  }

  showSuperIntelligence(): void {
    void this.router.navigateByUrl('/intelligence');
  }

  showDashboard(): void {
    this.exitOptionsWorkbench();
    void this.router.navigateByUrl(
      routerPathForState({
        ...this.navigationStateFromComponent(),
        centerView: 'market',
        marketKind: 'stocks',
        marketNavTab: 'dashboard',
      }),
    );
  }

  showOptions(): void {
    this.setMarketKind('options');
    void this.router.navigateByUrl(
      routerPathForState({
        ...this.navigationStateFromComponent(),
        centerView: 'market',
        marketKind: 'options',
        marketNavTab: 'options',
      }),
    );
  }

  /** On Dashboard: open cash index chart. On Options: switch index spot chart + option chain. */
  selectIndexTab(name: string): void {
    if (this.marketKind === 'options') {
      this.showOptionsUnderlyingChart(name);
      this.persistNavigationHash();
      return;
    }
    this.selectIndex(name);
    this.persistNavigationHash();
    this.scheduleChartLoad(true);
    this.bumpView();
  }

  /** Options workbench: NIFTY / BANKNIFTY / … spot chart (CE/PE rails stay on same index). */
  showOptionsUnderlyingChart(name: string): void {
    this.optionUnderlying = name;
    this.selectIndex(name);
    this.ensureOptionExpiry();
    this.optionsChartMode = 'underlying';
    this.optionChartError = '';
    this.pendingChartName = name;
    this.prepareChartInstrumentSwitch();
    this.requestOptionChainReload();
    this.refreshOptionsStrategyFeed();
    this.persistNavigationHash();
    this.ensureChartLiveWatch();
    this.scheduleChartLoad(true);
    this.bumpView();
  }

  /** Options workbench: trade ticket only for a selected CE/PE contract (not index spot). */
  optionsChartTradeEnabled(): boolean {
    return this.marketKind === 'options' && this.optionsChartMode === 'contract' && !!this.openedOption;
  }

  private exitOptionsWorkbench(): void {
    if (this.marketKind !== 'options') {
      return;
    }
    this.marketKind = 'stocks';
    this.openedOption = null;
    this.optionChartError = '';
    this.loadedChartName = '';
  }

  setHistoryRange(range: TradeHistoryRange): void {
    this.historyRange = range;
    this.historyDateFrom = null;
    this.historyDateTo = null;
    this.historyCustomDateOpen = false;
    this.historyPage = 1;
    this.historyDetailTradeId = null;
    this.historyPnlFilter = 'all';
    this.paperLedgerPage = 1;
    this.paperLedgerDetailTradeId = null;
    this.paperLedgerPnlFilter = 'all';
    this.historyReload.next();
    this.syncStrategyFocusUrlFromState();
  }

  private syncStrategyFocusUrlFromState(): void {
    if (!this.paperStrategyFilter) {
      return;
    }
    const query = this.historyPaperTradesQuery();
    const tab = this.tradePanelTab === 'paper' ? 'paper' : 'history';
    const source = this.paperStrategyFocus.snapshot()?.source ?? 'paper';
    this.paperStrategyFocus.open(this.paperStrategyFilter, query, { targetTab: tab, source });
    void this.router.navigateByUrl(
      buildPaperStrategyTradesUrl(this.paperStrategyFilter, query, { tab, source }),
      { replaceUrl: true },
    );
  }

  setMarketKind(kind: MarketKind): void {
    this.flushChartViewportPersist();
    this.marketKind = kind;
    if (kind === 'options') {
      this.optionsChartMode = 'contract';
      const pick =
        this.selectedName?.trim()
          ? this.selectedName.toUpperCase()
          : this.optionUnderlying;
      this.optionUnderlying = this.isIndex(pick) || this.boardData?.symbols.some((s) => s.name === pick)
        ? pick
        : 'NIFTY';
      this.selectIndex(this.optionUnderlying);
      this.ensureOptionExpiry();
      this.refreshOptionContractRails();
      if (!this.openedOption) {
        this.openedOption = this.atmContract(this.optionUnderlying, this.optionExpiry, this.optionSide);
      }
      this.loadedChartName = '';
      this.prefetchActiveIndexOptionChainInBackground(this.optionUnderlying);
      this.requestOptionChainReload();
    } else {
      this.openedOption = null;
      this.optionChartError = '';
      this.loadedChartName = '';
    }
    if (this.centerView === 'market') {
      this.ensureChartLiveWatch();
      this.scheduleChartLoad(true);
    }
  }

  openPicker(kind: MarketKind = this.marketKind): void {
    if (this.centerView !== 'market') {
      this.showDashboard();
    }
    this.pickerKind = kind;
    this.pickerQuery = '';
    this.pickerOpen = true;
    if (kind === 'options') {
      this.ensureOptionExpiry();
    }
    this.bumpView();
    queueMicrotask(() => {
      this.symbolSearchInput?.nativeElement.focus();
      this.positionSymbolSearchPanel();
    });
  }

  onSymbolSearchFocus(): void {
    this.pickerOpen = true;
    queueMicrotask(() => this.positionSymbolSearchPanel());
    this.bumpView();
  }

  onSymbolSearchInput(): void {
    this.pickerOpen = true;
    const parsed = parseSymbolSearchQuery(this.pickerQuery);
    if (parsed.indexNames[0]) {
      this.optionUnderlying = parsed.indexNames[0];
      this.ensureOptionExpiry();
    }
    this.positionSymbolSearchPanel();
    this.pickerSearchQuery$.next(this.pickerQuery);
    this.bumpView();
  }

  positionSymbolSearchPanel(): void {
    const el = this.symbolSearchInput?.nativeElement;
    if (!el) {
      return;
    }
    const rect = el.getBoundingClientRect();
    const width = Math.min(Math.max(rect.width, 320), 480);
    const margin = 8;
    let left = rect.left;
    if (left + width > window.innerWidth - margin) {
      left = window.innerWidth - width - margin;
    }
    left = Math.max(margin, left);
    this.symbolSearchPanelTop = rect.bottom + 8;
    this.symbolSearchPanelLeft = left;
    this.symbolSearchPanelWidth = width;
    this.bumpView();
  }

  closePicker(clearQuery = false): void {
    this.pickerOpen = false;
    if (clearQuery) {
      this.pickerQuery = '';
      this.pickerCatalogHits = [];
      this.pickerSearchQuery$.next('');
    }
    this.bumpView();
  }

  @HostListener('document:click', ['$event'])
  onDocumentClick(event: MouseEvent): void {
    if (!this.pickerOpen) {
      return;
    }
    const root = this.symbolSearchRoot?.nativeElement;
    const panel = document.getElementById('symbolSearchPanel');
    const target = event.target;
    if (!(target instanceof Node)) {
      return;
    }
    if (root?.contains(target) || panel?.contains(target)) {
      return;
    }
    this.pickerOpen = false;
    this.bumpView();
  }

  pickPickerUnderlying(name: string): void {
    this.optionUnderlying = name;
    this.ensureOptionExpiry();
  }

  setPickerKind(kind: MarketKind): void {
    this.pickerKind = kind;
    if (kind === 'options') {
      this.ensureOptionExpiry();
    }
    this.bumpView();
  }

  openStock(row: { name: string }): void {
    const onBoard = this.boardData?.symbols.find((s) => s.name === row.name);
    if (onBoard) {
      this.finishOpenStock(onBoard);
      return;
    }
    this.board
      .ensureSymbol(row.name)
      .pipe(take(1))
      .subscribe({
        next: (snap) => this.finishOpenStock(snap),
        error: () => this.bumpView(),
      });
  }

  private finishOpenStock(row: SymbolSnapshot): void {
    this.exitOptionsWorkbench();
    this.marketKind = 'stocks';
    this.marketNavTab = 'dashboard';
    this.openedOption = null;
    this.mergeBoardSymbol(row);
    this.select(row);
    this.scheduleChartLoad();
    this.closePicker();
    this.bumpView();
  }

  /** Keep zone chips in sync when a symbol is added from NSE search (not yet on the polled board). */
  private mergeBoardSymbol(row: SymbolSnapshot): void {
    if (!this.boardData) {
      return;
    }
    const idx = this.boardData.symbols.findIndex((s) => s.name === row.name);
    if (idx >= 0) {
      this.boardData.symbols[idx] = row;
    } else {
      this.boardData.symbols = [...this.boardData.symbols, row];
    }
  }

  openOption(contract: OptionContract): void {
    this.flushChartViewportPersist();
    this.marketNavTab = 'options';
    this.marketKind = 'options';
    this.optionsChartMode = 'contract';
    this.openedOption = contract;
    this.optionUnderlying = contract.underlying;
    this.optionExpiry = contract.expiry;
    this.optionSide = contract.side;
    this.selectIndex(contract.underlying);
    this.optionChartError = '';
    this.loadedChartName = '';
    this.lastChart = undefined;
    this.chartPaintedFromCache = false;
    this.lastAppliedChartKey = '';
    this.requestOptionChainReload();
    this.persistNavigationHash();
    this.ensureChartLiveWatch();
    this.scheduleChartLoad();
    this.closePicker();
    this.bumpView();
  }

  setOptionUnderlying(name: string): void {
    this.showOptionsUnderlyingChart(name);
    this.openedOption = this.atmContract(name, this.optionExpiry, this.optionSide);
  }

  setOptionExpiry(expiry: string): void {
    this.flushChartViewportPersist();
    this.optionExpiry = expiry;
    this.requestOptionChainReload();
    this.refreshOptionContractRails();
    if (this.openedOption) {
      this.optionsChartMode = 'contract';
      this.openedOption = this.makeContract(
        this.optionUnderlying,
        expiry,
        this.openedOption.strike,
        this.optionSide,
      );
      this.optionChartError = '';
      this.loadedChartName = '';
      this.persistNavigationHash();
      this.scheduleChartLoad();
    }
    this.bumpView();
  }

  /** Fire option-chain fetch immediately (cancels in-flight request via switchMap). */
  requestOptionChainReload(): void {
    this.ensureOptionExpiry();
    const key = this.optionChainWarmKey(this.optionUnderlying, this.optionExpiry);
    if (!this.hydrateOptionChainFromWarmCache(this.optionUnderlying, this.optionExpiry) && this.optionQuotesKey !== key) {
      this.optionQuotes = new Map();
      this.optionQuotesKey = key;
      this.optionChainLoading = true;
      this.refreshOptionContractRails();
      this.bumpView();
    }
    this.optionChainReload.next();
  }

  optionChainHasPrices(): boolean {
    return this.optionQuotes.size > 0;
  }

  /** First load for this index/expiry only — polls over an already painted chain must not flash. */
  optionPriceLoading(): boolean {
    return this.optionChainLoading && !this.optionChainHasPrices();
  }

  private optionChainWarmKey(underlying: string, expiry: string): string {
    return `${underlying.toUpperCase()}|${expiry}`;
  }

  private setOptionQuotesFromMarket(
    quotes: OptionMarketQuote[],
    underlying = this.optionUnderlying,
  ): void {
    const key = this.optionChainWarmKey(underlying, this.optionExpiry);
    const previous = key === this.optionQuotesKey ? this.optionQuotes : null;
    if (!previous) {
      this.optionTicks.clear();
    }
    this.optionQuotesKey = key;
    this.optionQuotes = new Map(
      quotes
        .filter((quote) => this.strikeWithinOptionWindow(Number(quote.strike), underlying))
        .map((quote) => {
          const side: OptionSide = quote.side?.toUpperCase() === 'PE' ? 'PE' : 'CE';
          const strike = Number(quote.strike);
          return [
            this.optionQuoteKey(strike, side),
            { ...quote, strike, side, changePercent: quote.changePercent },
          ];
        }),
    );
    if (previous) {
      const now = Date.now();
      for (const [quoteKey, quote] of this.optionQuotes) {
        const before = previous.get(quoteKey)?.last;
        const after = quote.last;
        if (before != null && after != null && after !== before) {
          this.optionTicks.set(quoteKey, { dir: after > before ? 'up' : 'down', at: now });
        }
      }
    }
  }

  /** Direction of the latest premium change, only while the flash is showing. */
  optionTick(contract: OptionContract): 'up' | 'down' | null {
    const tick = this.optionTicks.get(this.optionQuoteKey(contract.strike, contract.side));
    return tick && Date.now() - tick.at < AppComponent.OPTION_TICK_FLASH_MS ? tick.dir : null;
  }

  private rememberOptionChainWarm(underlying: string, expiry: string, quotes: OptionMarketQuote[]): void {
    if (!quotes.length) {
      return;
    }
    const key = this.optionChainWarmKey(underlying, expiry);
    this.optionChainWarmCache.set(key, quotes);
    this.optionChainWarmFetchedAt.set(key, Date.now());
    while (this.optionChainWarmCache.size > this.optionChainWarmCacheMax) {
      const oldest = this.optionChainWarmCache.keys().next().value;
      if (!oldest) {
        break;
      }
      this.optionChainWarmCache.delete(oldest);
      this.optionChainWarmFetchedAt.delete(oldest);
    }
    this.persistOptionChainWarm();
  }

  private persistOptionChainWarm(): void {
    try {
      const entries = [...this.optionChainWarmCache.entries()].map(([key, quotes]) => ({
        key,
        at: this.optionChainWarmFetchedAt.get(key) ?? 0,
        quotes,
      }));
      sessionStorage.setItem(AppComponent.OPTION_CHAIN_WARM_STORAGE_KEY, JSON.stringify(entries));
    } catch {
      // Storage full or unavailable — the in-memory cache still works.
    }
  }

  private restoreOptionChainWarm(): boolean {
    try {
      const raw = sessionStorage.getItem(AppComponent.OPTION_CHAIN_WARM_STORAGE_KEY);
      const entries = raw ? (JSON.parse(raw) as Array<{ key: string; at: number; quotes: OptionMarketQuote[] }>) : [];
      for (const entry of entries.slice(-this.optionChainWarmCacheMax)) {
        if (entry?.key && Array.isArray(entry.quotes) && entry.quotes.length) {
          this.optionChainWarmCache.set(entry.key, entry.quotes);
          this.optionChainWarmFetchedAt.set(entry.key, Number(entry.at) || 0);
        }
      }
      return entries.length > 0;
    } catch {
      return false;
    }
  }

  private optionChainWarmStillFresh(underlying: string, expiry: string): boolean {
    const key = this.optionChainWarmKey(underlying, expiry);
    const at = this.optionChainWarmFetchedAt.get(key) ?? 0;
    return Date.now() - at < AppComponent.OPTION_CHAIN_WARM_TTL_MS;
  }

  /**
   * Paint CE/PE rails instantly from the last known chain (any age); the live fetch that
   * always follows replaces it, so an older snapshot beats an empty "—" rail.
   */
  private hydrateOptionChainFromWarmCache(underlying: string, expiry: string): boolean {
    const key = this.optionChainWarmKey(underlying, expiry);
    const warm = this.optionChainWarmCache.get(key);
    if (!warm?.length) {
      return false;
    }
    if (underlying !== this.optionUnderlying || expiry !== this.optionExpiry) {
      return false;
    }
    this.setOptionQuotesFromMarket(warm);
    this.refreshOpenedOptionQuote();
    this.refreshOptionContractRails();
    this.bumpView();
    return true;
  }

  private resolveOptionChainPrefetchUnderlying(): string {
    if (this.marketKind === 'options' && this.optionUnderlying) {
      return this.optionUnderlying.toUpperCase();
    }
    const selected = this.selectedName?.toUpperCase() ?? '';
    if (this.isIndex(selected)) {
      return selected;
    }
    return 'NIFTY';
  }

  /** Warm ATM±500 chain for the active index only (not every tab at login). */
  private prefetchActiveIndexOptionChainInBackground(underlying = this.resolveOptionChainPrefetchUnderlying()): void {
    if (!this.brokerConnected || !underlying) {
      return;
    }
    const expiry = this.expiries(underlying)[0]?.id;
    if (!expiry || this.optionChainWarmStillFresh(underlying, expiry)) {
      return;
    }
    const generation = ++this.optionChainPrefetchGeneration;
    const u = underlying.toUpperCase();
    const exp = expiry;
    window.setTimeout(() => {
      if (generation !== this.optionChainPrefetchGeneration || !this.brokerConnected) {
        return;
      }
      this.board
        .optionChain(u, exp)
        .pipe(take(1), catchError(() => EMPTY))
        .subscribe((quotes) => {
          if (!quotes.length) {
            return;
          }
          this.rememberOptionChainWarm(u, exp, quotes);
          if (this.optionUnderlying === u && this.optionExpiry === exp && this.marketKind === 'options') {
            this.setOptionQuotesFromMarket(quotes);
            this.refreshOpenedOptionQuote();
            this.refreshOptionContractRails();
            this.bumpView();
          }
        });
    }, 0);
  }

  private invalidateOptionChainWarmCache(): void {
    this.optionChainPrefetchGeneration++;
    this.optionChainWarmCache.clear();
    this.optionChainWarmFetchedAt.clear();
  }

  setOptionSide(side: OptionSide): void {
    this.optionSide = side;
    if (this.openedOption) {
      this.optionsChartMode = 'contract';
      this.openedOption = this.makeContract(
        this.openedOption.underlying,
        this.openedOption.expiry,
        this.openedOption.strike,
        side,
      );
      this.optionChartError = '';
      this.loadedChartName = '';
      this.persistNavigationHash();
      this.scheduleChartLoad();
    }
  }

  pickerQueryActive(): boolean {
    return this.pickerQuery.trim().length > 0;
  }

  pickerStockRows(): Array<{ name: string; last: number | null; subtitle?: string }> {
    const parsed = parseSymbolSearchQuery(this.pickerQuery);
    const rows = this.boardData?.symbols ?? [];
    if (!parsed.raw) {
      const indexSet = new Set(this.indexTabs);
      const indices = this.indexTabs
        .map((name) => rows.find((s) => s.name === name))
        .filter((s): s is SymbolSnapshot => !!s)
        .map((s) => ({ name: s.name, last: this.pickerRowLast(s), subtitle: undefined }));
      const rest = rows
        .filter((s) => !indexSet.has(s.name))
        .slice(0, 6)
        .map((s) => ({ name: s.name, last: this.pickerRowLast(s), subtitle: undefined }));
      return [...indices, ...rest];
    }

    const boardMatches = rows
      .filter((s) => symbolMatchesStockQuery(s.name, [], parsed))
      .map((s) => ({ name: s.name, last: this.pickerRowLast(s), subtitle: undefined }));
    const boardNames = new Set(boardMatches.map((r) => r.name.toUpperCase()));
    const catalogMatches = this.pickerCatalogHits
      .filter((h) => !boardNames.has(h.name.toUpperCase()))
      .filter((h) => symbolMatchesStockQuery(h.name, [h.companyName, h.exchange], parsed))
      .map((h) => ({
        name: h.name,
        last: null,
        subtitle: h.companyName || h.exchange,
      }));
    return [...boardMatches, ...catalogMatches].slice(0, 24);
  }

  pickerSmartOptionRows(): OptionContract[] {
    const parsed = parseSymbolSearchQuery(this.pickerQuery);
    if (!parsed.raw) {
      return [];
    }

    const digitPrefix = digitPrefixFromQuery(parsed.raw);
    const digitsOnly = /^\d[\d,]*$/.test(parsed.raw.replace(/\s/g, ''));
    const matchedStocks = this.pickerStockRows().map((r) => r.name);
    const matchedFno = matchedStocks.filter((s) => hasListedOptions(s));
    const showOptions =
      parsed.strike != null ||
      digitPrefix != null ||
      parsed.optionSide != null ||
      parsed.indexNames.length > 0 ||
      parsed.wantsOptions ||
      digitsOnly ||
      (matchedFno.length > 0 && parsed.alphaTokens.length > 0);

    if (!showOptions) {
      return [];
    }

    const lastPrice = (name: string) => {
      const row = this.indexRow(name) ?? this.boardData?.symbols.find((s) => s.name === name);
      return row?.last ?? 0;
    };

    const underlyings = resolveOptionSearchUnderlyings(parsed, matchedStocks, this.indexTabs, lastPrice);
    if (!underlyings.length) {
      return [];
    }

    const out: OptionContract[] = [];
    for (const underlying of underlyings.slice(0, 2)) {
      const expiry = this.expiries(underlying)[0]?.id ?? '';
      if (!expiry) {
        continue;
      }
      const last = lastPrice(underlying);
      const step = this.isIndex(underlying) ? this.strikeStep(underlying) : equityOptionStrikeStep(last || parsed.strike || 0);
      const strikes: number[] = [];
      if (parsed.strike != null) {
        const rounded = roundStrikeToStep(parsed.strike, step);
        strikes.push(rounded, rounded - step, rounded + step);
        if (isFnoEquityUnderlying(underlying) && !strikes.includes(parsed.strike)) {
          const near = roundStrikeToStep(parsed.strike, step);
          if (Math.abs(near - parsed.strike) <= step) {
            strikes.push(parsed.strike);
          }
        }
      } else if (digitPrefix) {
        strikes.push(...strikesMatchingDigitPrefix(digitPrefix, step, last));
      } else {
        const atm = step > 0 ? roundStrikeToStep(last, step) : last;
        if (atm > 0) {
          strikes.push(atm);
        }
      }
      const sides: OptionSide[] = parsed.optionSide ? [parsed.optionSide] : ['CE', 'PE'];
      for (const strike of [...new Set(strikes.filter((s) => s > 0))].slice(0, 3)) {
        for (const side of sides) {
          out.push(this.makeContract(underlying, expiry, strike, side));
        }
      }
    }
    return out.slice(0, 20);
  }

  pickerOptions(): OptionContract[] {
    const smart = this.pickerSmartOptionRows();
    if (smart.length) {
      return smart;
    }
    const parsed = parseSymbolSearchQuery(this.pickerQuery);
    const q = parsed.raw.toLowerCase();
    const rows = this.optionChain(this.optionUnderlying, this.optionExpiry);
    if (!q) {
      return [];
    }
    const strikeText = parsed.strike != null ? String(parsed.strike) : '';
    return rows
      .filter((c) => {
        if (strikeText && String(c.strike) === strikeText) {
          return true;
        }
        return c.label.toLowerCase().includes(q) || String(c.strike).includes(q);
      })
      .slice(0, 24);
  }

  pickerShowUnifiedSearch(): boolean {
    const parsed = parseSymbolSearchQuery(this.pickerQuery);
    if (!parsed.raw) {
      return false;
    }
    if (parsed.strike != null || digitPrefixFromQuery(parsed.raw)) {
      return true;
    }
    const compact = parsed.raw.replace(/\s/g, '');
    if (/^\d{2,6}$/.test(compact.replace(/,/g, ''))) {
      return true;
    }
    return compact.length >= 1;
  }

  expiries(underlying = this.optionUnderlying): Array<{ id: string; label: string }> {
    const weekday = this.expiryWeekday(underlying);
    const monthlyOnly = this.hasMonthlyExpiryOnly(underlying);
    const dates: Date[] = [];
    const now = new Date();
    const from = new Date(now);
    from.setHours(0, 0, 0, 0);
    if (now.getHours() * 60 + now.getMinutes() >= 15 * 60 + 30) {
      from.setDate(from.getDate() + 1);
    }
    const nominal = new Date(from);
    for (let guard = 0; dates.length < 4 && guard < 400; guard++) {
      if (nominal.getDay() === weekday && (!monthlyOnly || this.isLastWeekdayOfMonth(nominal))) {
        // Exchanges move an expiry that falls on a holiday to the previous trading day.
        const actual = new Date(nominal);
        while (actual.getDay() === 0 || actual.getDay() === 6 || isNseTradingHoliday(this.localIsoDate(actual))) {
          actual.setDate(actual.getDate() - 1);
        }
        if (actual >= from) {
          dates.push(actual);
        }
      }
      nominal.setDate(nominal.getDate() + 1);
    }
    return dates.map((d) => ({
      id: this.localIsoDate(d),
      label: d.toLocaleDateString('en-GB', { day: '2-digit', month: 'short' }).toUpperCase(),
    }));
  }

  private localIsoDate(d: Date): string {
    const mm = String(d.getMonth() + 1).padStart(2, '0');
    const dd = String(d.getDate()).padStart(2, '0');
    return `${d.getFullYear()}-${mm}-${dd}`;
  }

  private optionStrikeWings(step: number): number {
    if (step <= 0) {
      return 0;
    }
    return Math.max(1, Math.ceil(AppComponent.OPTION_CHAIN_SPOT_RADIUS / step));
  }

  private atmStrikeForUnderlying(underlying: string): number {
    const row = this.indexRow(underlying) ?? this.selected;
    const last = row?.last ?? 0;
    const step = this.strikeStep(underlying);
    if (step <= 0 || last <= 0) {
      return 0;
    }
    return Math.round(last / step) * step;
  }

  optionChain(underlying: string, expiry: string): OptionContract[] {
    const step = this.strikeStep(underlying);
    const atm = this.atmStrikeForUnderlying(underlying);
    const wings = this.optionStrikeWings(step);
    const strikes: number[] = [];
    for (let i = -wings; i <= wings; i++) {
      const strike = atm + i * step;
      if (strike > 0) {
        strikes.push(strike);
      }
    }
    const expiryId = expiry || this.expiries(underlying)[0]?.id || '';
    const sides: OptionSide[] = ['CE', 'PE'];
    return strikes.flatMap((strike) => sides.map((side) => this.makeContract(underlying, expiryId, strike, side)));
  }

  ceContracts(): OptionContract[] {
    return this.optionCeCache;
  }

  peContracts(): OptionContract[] {
    return this.optionPeCache;
  }

  private refreshOptionContractRails(): void {
    if (!this.optionExpiry && this.marketKind === 'options') {
      this.ensureOptionExpiry();
    }
    const row = this.indexRow(this.optionUnderlying) ?? this.selected;
    let quoteSig = '';
    for (const quote of this.optionQuotes.values()) {
      quoteSig += `${quote.strike}|${quote.side}:${quote.last};`;
    }
    const rev = `${this.optionUnderlying}|${this.optionExpiry}|${row?.last ?? 0}|${quoteSig}`;
    if (rev === this.optionListRev) {
      return;
    }
    this.optionListRev = rev;
    const chain = this.contractsForOptionRails();
    this.optionCeCache = chain.filter((contract) => contract.side === 'CE');
    this.optionPeCache = chain.filter((contract) => contract.side === 'PE');
  }

  /**
   * ATM grid from board spot, merged with any broker chain strikes so premiums always align to a row.
   */
  private contractsForOptionRails(): OptionContract[] {
    const expiry = this.optionExpiry || this.expiries(this.optionUnderlying)[0]?.id || '';
    const keys = new Set<string>();
    const out: OptionContract[] = [];
    for (const row of this.optionChain(this.optionUnderlying, expiry)) {
      const key = this.optionQuoteKey(row.strike, row.side);
      if (keys.has(key)) {
        continue;
      }
      keys.add(key);
      out.push(this.makeContract(this.optionUnderlying, expiry, row.strike, row.side));
    }
    for (const quote of this.optionQuotes.values()) {
      const side: OptionSide = quote.side?.toUpperCase() === 'PE' ? 'PE' : 'CE';
      const strike = Number(quote.strike);
      if (!this.strikeWithinOptionWindow(strike, this.optionUnderlying)) {
        continue;
      }
      const key = this.optionQuoteKey(strike, side);
      if (keys.has(key)) {
        continue;
      }
      keys.add(key);
      out.push(this.makeContract(this.optionUnderlying, expiry, strike, side));
    }
    out.sort((a, b) => {
      if (a.strike !== b.strike) {
        return a.strike - b.strike;
      }
      return a.side === 'CE' ? -1 : 1;
    });
    return out;
  }

  private refreshOpenedOptionQuote(): void {
    if (!this.openedOption) {
      return;
    }
    const refreshed = this.makeContract(
      this.openedOption.underlying,
      this.openedOption.expiry,
      this.openedOption.strike,
      this.openedOption.side,
    );
    this.openedOption.last = refreshed.last;
    this.openedOption.changePoints = refreshed.changePoints;
    this.openedOption.changePercent = refreshed.changePercent;
    this.openedOption.previousClose = refreshed.previousClose;
    if (this.optionsChartTradeEnabled()) {
      this.syncOptionLiveChart();
    }
  }

  optionSelected(contract: OptionContract): boolean {
    return (
      this.openedOption?.label === contract.label &&
      this.openedOption?.expiry === contract.expiry &&
      this.openedOption?.side === contract.side
    );
  }

  optionTone(contract: OptionContract): 'up' | 'down' | 'flat' {
    if ((contract.changePercent ?? 0) > 0) {
      return 'up';
    }
    if ((contract.changePercent ?? 0) < 0) {
      return 'down';
    }
    return 'flat';
  }

  optionIsAtm(contract: OptionContract): boolean {
    const row = this.indexRow(contract.underlying) ?? this.selected;
    const step = this.strikeStep(contract.underlying);
    if (!row || step <= 0) {
      return false;
    }
    const atm = Math.round(row.last / step) * step;
    return contract.strike === atm;
  }

  private optionQuoteKey(strike: number, side: OptionSide): string {
    return `${strike}|${side}`;
  }

  private ensureOptionExpiry(): void {
    const ids = this.expiries(this.optionUnderlying).map((e) => e.id);
    if (!this.optionExpiry || !ids.includes(this.optionExpiry)) {
      this.optionExpiry = ids[0] ?? '';
    }
  }

  private atmContract(underlying: string, expiry: string, side: OptionSide): OptionContract {
    const chain = this.optionChain(underlying, expiry).filter((c) => c.side === side);
    const mid = chain[Math.floor(chain.length / 2)];
    return mid ?? this.makeContract(underlying, expiry, 0, side);
  }

  private makeContract(underlying: string, expiry: string, strike: number, side: OptionSide): OptionContract {
    const expiryLabel =
      this.expiries(underlying).find((e) => e.id === expiry)?.label ?? expiry;
    const strikeText = Number.isInteger(strike) ? String(strike) : strike.toFixed(2);
    const quote = this.optionQuotes.get(this.optionQuoteKey(strike, side));
    return {
      underlying,
      expiry,
      expiryLabel,
      strike,
      side,
      label: `${underlying} ${expiryLabel} ${strikeText} ${side}`,
      last: quote?.last,
      changePoints:
        quote && quote.previousClose > 0
          ? quote.last - quote.previousClose
          : undefined,
      changePercent: quote?.changePercent,
      previousClose: quote?.previousClose,
    };
  }

  /** NIFTY expires weekly on Tuesday, SENSEX weekly on Thursday; other indices expire on the month's last Tuesday. */
  private expiryWeekday(underlying: string): number {
    return underlying === 'SENSEX' ? 4 : 2;
  }

  /** Only NIFTY and SENSEX list weekly contracts; stock options and the other indices have no weekly dates. */
  private hasMonthlyExpiryOnly(underlying: string): boolean {
    const u = underlying.toUpperCase();
    return u !== 'NIFTY' && u !== 'SENSEX';
  }

  private isLastWeekdayOfMonth(day: Date): boolean {
    const weekLater = new Date(day);
    weekLater.setDate(day.getDate() + 7);
    return weekLater.getMonth() !== day.getMonth();
  }

  private strikeWithinOptionWindow(strike: number, underlying: string): boolean {
    const atm = this.atmStrikeForUnderlying(underlying);
    if (atm <= 0) {
      return true;
    }
    return Math.abs(strike - atm) <= AppComponent.OPTION_CHAIN_SPOT_RADIUS;
  }

  private strikeStep(underlying: string): number {
    if (underlying === 'BANKNIFTY' || underlying === 'SENSEX') {
      return 100;
    }
    if (underlying === 'FINNIFTY' || underlying === 'NIFTY') {
      return 50;
    }
    if (underlying === 'MIDCPNIFTY') {
      return 25;
    }
    const spot = this.indexRow(underlying)?.last ?? 0;
    return equityOptionStrikeStep(spot);
  }

  displayAvailableFunds(): number | null {
    return this.brokerAvailableFunds ?? this.paperAgent?.brokerAvailableFunds ?? null;
  }

  displayUtilizedFunds(): number | null {
    if (this.centerView === 'trades' && this.tradePanelTab === 'paper') {
      const manualDeployed = this.manualPaperBook?.capital?.deployedCapital;
      if (manualDeployed != null && manualDeployed > 0) {
        return manualDeployed;
      }
      const fromOpen = this.paperDisplayPositions().reduce(
        (sum, p) => sum + (p.capitalRequired ?? 0),
        0,
      );
      if (fromOpen > 0) {
        return fromOpen;
      }
    }
    return this.brokerUtilizedFunds ?? this.paperAgent?.brokerUtilizedFunds ?? null;
  }

  setLiveBookView(view: LiveBookView): void {
    this.liveBookView = view;
    if (view === 'orders') {
      this.liveOrderFilter = 'executed';
    }
    this.bumpView();
  }

  setLiveOrderFilter(filter: LiveOrderFilter): void {
    this.liveOrderFilter = filter;
    this.bumpView();
  }

  /** Proposal awaiting live confirm or broker submit (live API first, then paper agent). */
  livePendingProposal(): PaperTradeProposal | null {
    return this.liveAgent?.pendingProposal ?? this.paperAgent?.pendingTrade ?? null;
  }

  liveExecutionTrades(): LiveTrade[] {
    const trades = this.liveAgent?.trades ?? [];
    return [...trades].sort((left, right) => Date.parse(right.createdAt) - Date.parse(left.createdAt));
  }

  liveActiveExecutionTrades(): LiveTrade[] {
    return this.liveExecutionTrades().filter((trade) => this.liveTradeIsInFlight(trade.status));
  }

  liveTradeIsInFlight(status: string): boolean {
    const normalized = status.trim().toUpperCase();
    return (
      normalized === 'SUBMITTING'
      || normalized === 'OPEN'
      || normalized === 'OPEN_NRML'
      || normalized === 'EXITING'
    );
  }

  liveTradeStatusLabel(status: string): string {
    const normalized = status.trim().toUpperCase();
    switch (normalized) {
      case 'SUBMITTING':
        return 'Submitting to broker';
      case 'OPEN':
        return 'Open (MIS)';
      case 'OPEN_NRML':
        return 'Open (NRML)';
      case 'EXITING':
        return 'Exiting';
      case 'CLOSED':
        return 'Closed';
      case 'FAILED':
      case 'EXIT_FAILED':
      case 'CONVERSION_FAILED':
        return 'Failed';
      default:
        return status;
    }
  }

  liveEventsForTrade(tradeId: string): LiveExecutionEvent[] {
    return (this.liveAgent?.events ?? [])
      .filter((event) => event.tradeId === tradeId)
      .sort((left, right) => Date.parse(right.at) - Date.parse(left.at))
      .slice(0, 6);
  }

  liveRecentExecutionEvents(): LiveExecutionEvent[] {
    return [...(this.liveAgent?.events ?? [])]
      .sort((left, right) => Date.parse(right.at) - Date.parse(left.at))
      .slice(0, 8);
  }

  liveOpenPositionCount(): number {
    return (this.liveAgent?.brokerPositions ?? []).filter((row) => row.quantity !== 0).length;
  }

  livePositionRows() {
    return this.liveAgent?.brokerPositions ?? [];
  }

  liveAllOrderRows() {
    return [...(this.liveAgent?.brokerOrders ?? [])].sort((left, right) => {
      const leftTime = left.updatedAt ? Date.parse(left.updatedAt) : 0;
      const rightTime = right.updatedAt ? Date.parse(right.updatedAt) : 0;
      return rightTime - leftTime;
    });
  }

  livePendingOrderCount(): number {
    return this.liveAllOrderRows().filter((row) => this.isPendingOrder(row)).length;
  }

  liveExecutedOrderCount(): number {
    return this.liveAllOrderRows().filter((row) => this.isExecutedOrder(row)).length;
  }

  liveTriggerOrderCount(): number {
    return this.liveAllOrderRows().filter((row) => this.isTriggerOrder(row)).length;
  }

  liveFilteredOrders() {
    return this.liveAllOrderRows().filter((row) => {
      if (this.liveOrderFilter === 'pending') return this.isPendingOrder(row);
      if (this.liveOrderFilter === 'executed') return this.isExecutedOrder(row);
      return this.isTriggerOrder(row);
    });
  }

  livePositionLtp(row: { lastPrice: number; averagePrice: number; quantity: number }): number | null {
    return row.lastPrice > 0 ? row.lastPrice : null;
  }

  livePositionLtpChange(row: { lastPrice: number; averagePrice: number; quantity: number }): { points: number; percent: number } | null {
    if (row.quantity === 0 || row.lastPrice <= 0 || row.averagePrice <= 0) {
      return null;
    }
    const points = row.lastPrice - row.averagePrice;
    return { points, percent: (points / row.averagePrice) * 100 };
  }

  liveOrderLtp(symbol: string): number | null {
    const position = (this.liveAgent?.brokerPositions ?? []).find((row) => row.tradingSymbol === symbol);
    return position && position.lastPrice > 0 ? position.lastPrice : null;
  }

  liveOrderLtpChange(symbol: string, tradedPrice: number): { points: number; percent: number } | null {
    const ltp = this.liveOrderLtp(symbol);
    if (ltp == null || tradedPrice <= 0) {
      return null;
    }
    const points = ltp - tradedPrice;
    return { points, percent: (points / tradedPrice) * 100 };
  }

  formatLiveSymbol(symbol: string): { title: string; subtitle: string; right: string } {
    const match = symbol.match(/^([A-Z]+)(\d{2})([A-Z]{3})(\d+)(CE|PE)$/i);
    if (!match) {
      return { title: symbol, subtitle: '', right: '' };
    }
    return {
      title: match[1],
      subtitle: `${match[2]} ${match[3]} ${match[4]}`,
      right: match[5].toUpperCase(),
    };
  }

  liveOrderStatusLabel(status: string): string {
    const normalized = status.trim().toUpperCase();
    if (normalized.includes('COMPLETE') || normalized.includes('FILLED')) {
      return 'Executed';
    }
    if (normalized.includes('CANCEL')) {
      return 'Cancelled';
    }
    if (normalized.includes('REJECT')) {
      return 'Rejected';
    }
    if (normalized.includes('TRIGGER')) {
      return 'Trigger pending';
    }
    return status || 'Pending';
  }

  isPendingOrder(order: { status: string; filledQuantity: number; quantity: number; orderType: string }): boolean {
    const status = order.status.trim().toUpperCase();
    if (this.isExecutedOrder(order) || this.isTriggerOrder(order)) {
      return false;
    }
    return status.includes('OPEN') || status.includes('PENDING') || status.includes('AMO') || order.filledQuantity < order.quantity;
  }

  isExecutedOrder(order: { status: string; filledQuantity: number; quantity: number }): boolean {
    const status = order.status.trim().toUpperCase();
    return status.includes('COMPLETE') || status.includes('FILLED')
      || (order.quantity > 0 && order.filledQuantity >= order.quantity);
  }

  isTriggerOrder(order: { status: string; orderType: string }): boolean {
    const type = order.orderType.trim().toUpperCase();
    const status = order.status.trim().toUpperCase();
    return type.includes('SL') || type.includes('TRIGGER') || type.includes('STOP') || status.includes('TRIGGER');
  }

  readonly liveTerminalIndices = ['NIFTY', 'BANKNIFTY', 'FINNIFTY', 'SENSEX'];
  readonly liveExecutionStepLabels = ['Signal', 'Submitted', 'Filled', 'Managing', 'Exit'];

  liveBrokerOnline(): boolean {
    return this.brokerConnected && !!this.liveAgent?.brokerConnected;
  }

  liveTerminalActiveCount(): number {
    return this.liveActiveExecutionTrades().length;
  }

  liveSyncLabel(): string {
    const at = this.liveAgent?.updatedAt;
    if (!at) {
      return '—';
    }
    return new Date(at).toLocaleString('en-IN', {
      day: '2-digit',
      month: 'short',
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
      hour12: false,
      timeZone: 'Asia/Kolkata',
    }) + ' IST';
  }

  liveActivityFeedEvents(): LiveExecutionEvent[] {
    return [...(this.liveAgent?.events ?? [])]
      .sort((left, right) => Date.parse(right.at) - Date.parse(left.at))
      .slice(0, 24);
  }

  liveTradeProposalFor(trade: LiveTrade): PaperTradeProposal | null {
    const pending = this.livePendingProposal();
    if (pending?.id === trade.id) {
      return pending;
    }
    return null;
  }

  liveTradeRiskFrame(trade: LiveTrade): {
    stopLoss: number | null;
    target: number | null;
    maxRisk: number;
    maxReward: number;
    rewardRisk: number;
  } {
    const proposal = this.liveTradeProposalFor(trade);
    if (proposal) {
      return {
        stopLoss: proposal.stopLoss,
        target: proposal.target,
        maxRisk: proposal.maxRisk || 0,
        maxReward: proposal.maxReward || 0,
        rewardRisk: proposal.rewardRisk || 0,
      };
    }
    const hist = (this.tradeHistory?.trades ?? []).find((row) => row.id === trade.id);
    if (hist) {
      const rr = hist.maxRisk > 0 ? hist.maxReward / hist.maxRisk : 0;
      return {
        stopLoss: hist.stopLoss ?? null,
        target: hist.target ?? null,
        maxRisk: hist.maxRisk,
        maxReward: hist.maxReward,
        rewardRisk: rr,
      };
    }
    return { stopLoss: null, target: null, maxRisk: 0, maxReward: 0, rewardRisk: 0 };
  }

  liveTradeEntryOrders(trade: LiveTrade): LiveOrder[] {
    const entry = trade.orders.filter((order) => order.purpose === 'ENTRY' && order.filledQuantity > 0 && order.averagePrice > 0);
    if (entry.length) {
      return entry;
    }
    return trade.orders.filter((order) => order.filledQuantity > 0 && order.averagePrice > 0);
  }

  liveTradeEntryAvg(trade: LiveTrade): number | null {
    const orders = this.liveTradeEntryOrders(trade);
    if (!orders.length) {
      return null;
    }
    let qty = 0;
    let value = 0;
    for (const order of orders) {
      const filled = order.filledQuantity;
      qty += filled;
      value += order.averagePrice * filled;
    }
    return qty > 0 ? value / qty : null;
  }

  liveTradeLivePnl(trade: LiveTrade): number {
    const symbols = new Set(trade.orders.map((order) => order.symbol));
    return (this.liveAgent?.brokerPositions ?? [])
      .filter((row) => symbols.has(row.tradingSymbol) && row.quantity !== 0)
      .reduce((sum, row) => sum + row.pnl, 0);
  }

  liveTradeMarkPrice(trade: LiveTrade): number | null {
    const orders = this.liveTradeEntryOrders(trade);
    if (!orders.length) {
      return null;
    }
    const positions = this.liveAgent?.brokerPositions ?? [];
    let qty = 0;
    let value = 0;
    for (const order of orders) {
      const position = positions.find((row) => row.tradingSymbol === order.symbol);
      const ltp = position && position.lastPrice > 0 ? position.lastPrice : order.averagePrice;
      const filled = order.filledQuantity;
      qty += filled;
      value += ltp * filled;
    }
    return qty > 0 ? value / qty : null;
  }

  liveTradeProgress(trade: LiveTrade): { percent: number; markerPercent: number } | null {
    const { stopLoss, target } = this.liveTradeRiskFrame(trade);
    const entry = this.liveTradeEntryAvg(trade);
    const current = this.liveTradeMarkPrice(trade);
    if (stopLoss == null || target == null || entry == null || current == null) {
      return null;
    }
    const span = target - stopLoss;
    if (Math.abs(span) < 1e-6) {
      return null;
    }
    const percent = Math.min(100, Math.max(0, ((current - stopLoss) / span) * 100));
    const markerPercent = Math.min(100, Math.max(0, ((entry - stopLoss) / span) * 100));
    return { percent, markerPercent };
  }

  liveTradeStepIndex(status: string): number {
    const normalized = status.trim().toUpperCase();
    if (normalized === 'SUBMITTING') {
      return 1;
    }
    if (normalized === 'OPEN' || normalized === 'OPEN_NRML') {
      return 3;
    }
    if (normalized === 'EXITING') {
      return 4;
    }
    if (normalized === 'CLOSED') {
      return 5;
    }
    if (normalized.includes('FAIL')) {
      return 1;
    }
    return 0;
  }

  liveTradeStepState(trade: LiveTrade, step: number): 'done' | 'active' | 'pending' | 'failed' {
    const normalized = trade.status.trim().toUpperCase();
    const failed = normalized.includes('FAIL');
    const current = this.liveTradeStepIndex(trade.status);
    if (failed && step === 1) {
      return 'failed';
    }
    if (step < current) {
      return 'done';
    }
    if (step === current) {
      return failed ? 'failed' : 'active';
    }
    return 'pending';
  }

  liveIndexMonitorState(index: string): 'active' | 'ready' | 'offline' {
    if (!this.liveBrokerOnline()) {
      return 'offline';
    }
    const active = this.liveActiveExecutionTrades().some(
      (trade) => trade.underlying.trim().toUpperCase() === index,
    );
    return active ? 'active' : 'ready';
  }

  liveTerminalShowEmpty(): boolean {
    return !this.livePendingProposal()
      && this.liveActiveExecutionTrades().length === 0;
  }

  formatLiveStrategyLabel(strategy: string): string {
    return formatPaperHistoryStrategyLabel(strategy);
  }

  /** History/live fallback when strategy name missing — defaults blank types to OPTION. */
  displayInstrumentType(raw: string | null | undefined): string {
    return formatInstrumentTypeDisplay(raw);
  }

  liveTradeCapitalUsed(trade: LiveTrade): number {
    const proposal = this.liveTradeProposalFor(trade);
    if (proposal) {
      return this.paperProposalCapital(proposal);
    }
    const hist = (this.tradeHistory?.trades ?? []).find((row) => row.id === trade.id);
    if (hist?.capitalRequired != null && hist.capitalRequired > 0) {
      return hist.capitalRequired;
    }
    const entry = this.liveTradeEntryAvg(trade);
    const qty = this.liveTradeTotalQuantity(trade);
    return entry != null && qty > 0 ? entry * qty : 0;
  }

  liveTradeTotalQuantity(trade: LiveTrade): number {
    const orders = this.liveTradeEntryOrders(trade);
    if (!orders.length) {
      return trade.orders.reduce((sum, order) => sum + order.quantity, 0);
    }
    return orders.reduce((sum, order) => sum + order.filledQuantity, 0);
  }

  liveTradeDirection(trade: LiveTrade): string {
    const proposal = this.liveTradeProposalFor(trade);
    if (proposal?.direction) {
      return proposal.direction;
    }
    const hist = (this.tradeHistory?.trades ?? []).find((row) => row.id === trade.id);
    return hist?.direction ?? '—';
  }

  liveFundsAvailableOk(): boolean {
    const funds = this.displayAvailableFunds();
    return funds != null && funds > 0;
  }

  liveMarketOpen(): boolean {
    return !!this.liveAgent?.marketSession?.isOpen;
  }

  liveActiveProductLabel(): string {
    if (this.liveAgent?.zoneAutoLiveArmed) {
      return this.liveAgent.zoneAutoLiveProduct || this.liveProduct;
    }
    return this.liveProduct;
  }

  liveActivityEventHeadline(event: LiveExecutionEvent): string {
    const type = event.type.trim().toUpperCase();
    if (type.includes('SIGNAL')) {
      return 'Signal generated';
    }
    if (type.includes('SUBMIT') || type.includes('ORDER')) {
      return 'Order submitted';
    }
    if (type.includes('FILL') || type.includes('COMPLETE')) {
      return 'Order filled';
    }
    if (type.includes('PNL') || type.includes('P/L')) {
      return 'P&L updated';
    }
    if (type.includes('EXIT')) {
      return 'Exit triggered';
    }
    return event.type || 'Event';
  }

  viewLiveTradeDetails(tradeId: string): void {
    this.liveDetailTradeId = tradeId;
    this.setLiveBookView('orders');
    this.bumpView();
    queueMicrotask(() => {
      document.getElementById('live-broker-book')?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    });
  }

  liveTradeDetailsExpanded(tradeId: string): boolean {
    return this.liveDetailTradeId === tradeId;
  }

  onBrokerProviderChange(): void {
    if (this.brokerConnected || this.otpRequested || this.brokerBusy) {
      return;
    }
    this.otp = '';
    this.brokerMessage = 'Click Request OTP, then enter the code from your phone.';
    this.bumpView();
  }

  private brokerHttpErrorMessage(err: unknown, brokerLabel: string): string {
    if (err && typeof err === 'object' && 'name' in err && (err as { name: string }).name === 'TimeoutError') {
      return `${brokerLabel} request timed out. SMS may still arrive — enter the code if you received it.`;
    }
    if (err instanceof HttpErrorResponse) {
      if (err.status === 404) {
        return `${brokerLabel} login API not found (404). Restart the backend from the latest code — your running API on port 45211 is outdated.`;
      }
      if (err.status === 0) {
        return `Cannot reach the backend (port 45211). Run start-app.ps1 or restart the backend window, then use http://127.0.0.1:45212 (not a file:// URL).`;
      }
      if (err.status === 504 || err.status === 408) {
        return `${brokerLabel} request timed out. The server may still have triggered SMS.`;
      }
      const body = err.error as { message?: string } | null;
      if (body?.message) {
        return body.message;
      }
      return `${brokerLabel} request failed (HTTP ${err.status}).`;
    }
    return `${brokerLabel} connect failed. Is the backend running on port 45211?`;
  }

  private focusBrokerOtpInput(): void {
    queueMicrotask(() => {
      const input = document.querySelector<HTMLInputElement>('input.broker-otp-input:not([disabled])');
      input?.focus();
      input?.select();
    });
  }

  requestBrokerOtp(): void {
    if (!this.auth.isAuthenticated) {
      this.brokerMessage =
        'Platform login required: open Login (account menu) and sign in as Admin, then use Broker for m.Stock credentials.';
      this.bumpView();
      return;
    }
    if (!this.canManagePlatformBroker()) {
      this.brokerMessage =
        'Only the platform admin connects m.Stock. Charts use that shared session for every logged-in user.';
      this.bumpView();
      return;
    }
    if (this.brokerConnected) {
      return;
    }
    const credentials = this.brokerOtpSendCredentials();
    if (!credentials) {
      this.brokerMessage = 'Enter your m.Stock user ID and password, then Request OTP.';
      this.brokerEditingCredentials = true;
      this.openBrokerHubForLogin();
      this.bumpView();
      return;
    }
    if (this.brokerNeedsApiKeyInUi()) {
      this.brokerMessage =
        'm.Stock Type A API key is required. Set MStock:ApiKey in backend user secrets (see HOW-TO-RUN.md) or expand One-time setup in this panel and paste your key from trade.mstock.com → API.';
      this.brokerEditingCredentials = true;
      this.openBrokerHubForLogin();
      this.bumpView();
      return;
    }
    this.persistBrokerCredentialsAfterLogin();
    this.brokerProvider = 'mstock';
    // Keep entry open for the whole OTP flow (SMS can arrive even if HTTP times out).
    this.otpRequested = true;
    this.brokerBusy = true;
    this.otp = '';
    this.brokerMessage = 'Requesting OTP from m.Stock…';
    this.bumpView();
    this.http
      .post<{ status?: string; message?: string }>('/api/broker/otp/send', {
        username: credentials.username,
        password: credentials.password,
        apiKey: this.resolveBrokerApiKeyForRequest(credentials),
      })
      .pipe(timeout(90_000))
      .subscribe({
        next: (res) => {
          this.brokerBusy = false;
          this.brokerConnected = false;
          this.brokerAvailableFunds = null;
          this.brokerUtilizedFunds = null;
          if (brokerOtpSendSucceeded(res)) {
            this.otpRequested = true;
            this.brokerMessage = 'OTP sent. Enter the code below and click Submit OTP.';
            this.focusBrokerOtpInput();
          } else if (brokerLoginRejectedMessage(res.message)) {
            this.otpRequested = false;
            this.brokerMessage =
              (res.message || 'Login failed.')
              + ' Use your m.Stock client ID or registered mobile and the same password as the m.Stock app. Check API key if you use Type A API.';
            this.openBrokerHubForLogin();
          } else {
            this.otpRequested = true;
            this.brokerMessage =
              (res.message || 'Broker did not confirm OTP delivery.')
              + ' If you already received SMS, enter the code and click Submit.';
            this.focusBrokerOtpInput();
          }
          this.bumpView();
        },
        error: (err: unknown) => {
          this.brokerBusy = false;
          this.otpRequested = true;
          this.brokerMessage =
            this.brokerHttpErrorMessage(err, 'OTP')
            + ' If you received SMS, enter the code and click Submit.';
          this.bumpView();
          this.focusBrokerOtpInput();
        },
      });
  }

  submitBrokerOtp(): void {
    if (!this.canManagePlatformBroker()) {
      return;
    }
    if (!this.otpRequested) {
      this.brokerMessage = 'Click Request OTP first.';
      return;
    }
    const code = this.otp.trim();
    if (!code) {
      this.brokerMessage = 'Enter the OTP from your phone.';
      return;
    }
    if (this.brokerNeedsApiKeyInUi()) {
      this.brokerMessage =
        'Before Submit OTP: set MStock:ApiKey once in backend user secrets, or add your Type A API key under One-time setup in this panel.';
      this.openBrokerHubForLogin();
      this.bumpView();
      return;
    }
    this.brokerBusy = true;
    this.brokerMessage = 'Verifying OTP with m.Stock…';
    this.bumpView();
    const credentials = this.brokerOtpSendCredentials();
    this.http
      .post<{ status?: string; connected?: boolean; message?: string }>('/api/broker/otp/verify', {
        otp: code,
        apiKey: credentials ? this.resolveBrokerApiKeyForRequest(credentials) : undefined,
      })
      .pipe(
        timeout(45_000),
        finalize(() => {
          this.brokerBusy = false;
          this.bumpView();
        }),
      )
      .subscribe({
      next: (res) => {
        this.brokerConnected = !!res.connected;
        if (this.brokerConnected) {
          this.brokerBarCollapsed = true;
          this.otp = '';
          this.otpRequested = false;
          this.persistBrokerCredentialsAfterLogin();
        } else {
          this.otpRequested = true;
        }
        this.brokerMessage = res.message || (this.brokerConnected ? 'Live market prices active.' : 'OTP submit failed.');
        if (this.brokerConnected) {
          this.closeBrokerHub();
          this.brokerSession.refresh();
          this.boardPoll.retry();
        } else {
          this.brokerAvailableFunds = null;
          this.brokerUtilizedFunds = null;
          this.focusBrokerOtpInput();
        }
        this.bumpView();
      },
      error: (err: unknown) => {
        this.otpRequested = true;
        this.brokerMessage = this.brokerHttpErrorMessage(err, 'OTP submit');
        this.focusBrokerOtpInput();
      },
    });
  }

  private applyBrokerSession(res: {
    connected?: boolean;
    provider?: string | null;
    displayName?: string | null;
    availableFunds?: number | null;
    utilizedFunds?: number | null;
    restSessionValid?: boolean | null;
  }): void {
    const wasConnected = this.brokerConnected;
    this.brokerConnected = !!res.connected;
    if (this.brokerConnected) {
      this.brokerBarCollapsed = true;
    } else if (wasConnected) {
      this.invalidateOptionChainWarmCache();
    }
    if (res.restSessionValid === undefined) {
      this.brokerMstockRestValid = null;
    } else {
      this.brokerMstockRestValid = res.restSessionValid;
    }
    if (this.brokerConnected && !wasConnected) {
      this.closeBrokerHub();
      void this.chartLive.syncWatch(this.chartLiveWatchName(), this.chartInterval).catch(() => undefined);
      this.prefetchIndexChartsInBackground();
      this.prefetchActiveIndexOptionChainInBackground();
      if (this.marketKind === 'options' && this.centerView === 'market') {
        this.ensureOptionExpiry();
        this.hydrateOptionChainFromWarmCache(this.optionUnderlying, this.optionExpiry);
        this.requestOptionChainReload();
      }
    }
    if (res.provider === 'mstock') {
      this.brokerProvider = 'mstock';
    } else if (res.provider === 'dhan') {
      this.brokerProvider = 'dhan';
    }
    if (res.displayName) {
      this.brokerDisplayName = res.displayName;
    }
    if (this.brokerConnected) {
      this.brokerAvailableFunds = res.availableFunds ?? this.brokerAvailableFunds;
      this.brokerUtilizedFunds = res.utilizedFunds ?? this.brokerUtilizedFunds;
      if (!this.otpRequested && !this.brokerBusy) {
        if (this.brokerMstockSessionStale()) {
          this.brokerMessage =
            'm.Stock session is stale (invalid on broker). Disconnect, then Request OTP to reconnect.';
        } else {
          this.brokerMessage = `Connected to ${this.brokerDisplayName}. Live market prices active.`;
        }
      }
      this.bumpView();
      return;
    }

    this.brokerAvailableFunds = null;
    this.brokerUtilizedFunds = null;
    if (!this.otpRequested && !this.brokerBusy) {
      this.onBrokerProviderChange();
    }
    this.bumpView();
  }

  retry(): void {
    this.state = 'loading';
    this.lastAppliedLayoutKey = '';
    this.lastAppliedFeed = '';
    this.boardPoll.retry();
    this.bumpView();
  }

  setChartInterval(id: string): void {
    if (id === this.chartInterval) {
      return;
    }
    // Save current TF zoom before key changes / remount.
    this.flushChartViewportPersist();
    this.chartInterval = id;
    this.loadedChartName = '';
    this.chartBusy = false;
    this.chartPollInFlight = false;
    this.drawTool = 'none';
    this.trendFrom = undefined;
    this.drawingStatus = '';
    this.prepareChartInstrumentSwitch();
    this.ensureChartLiveWatch();
    this.scheduleChartLoad(true);
    this.bumpView();
  }

  setChartViewMode(mode: 'full' | 'max'): void {
    this.chartViewMode = mode;
    this.bumpView();
    // Resize canvas only — do not steal pan/zoom when Max/Chart chrome changes host size.
    queueMicrotask(() => this.syncChartHostSize(false));
  }

  cycleChartViewMode(): void {
    this.setChartViewMode(this.chartViewMode === 'full' ? 'max' : 'full');
  }

  chartIstClock(): string {
    return new Intl.DateTimeFormat('en-IN', {
      timeZone: 'Asia/Kolkata',
      hour12: false,
      hour: '2-digit',
      minute: '2-digit',
      second: '2-digit',
    }).format(new Date());
  }

  refreshChart(): void {
    if (!this.shouldPollChartHost()) {
      return;
    }
    // Keep pan/zoom if a remount happens while history reloads.
    this.flushChartViewportPersist();
    this.chartRefreshPending = true;
    this.chartFullHistoryPending = true;
    this.chartPaintedFromCache = !!this.lastChart?.candles?.length;
    this.loadedChartName = '';
    this.chartBusy = false;
    this.chartPollInFlight = false;
    this.scheduleChartLoad(true);
    this.bumpView();
  }

  onHistoricalZoneDateChange(event: Event): void {
    const date = (event.target as HTMLInputElement).value;
    this.historicalZoneDate = date;
    this.historicalZone = undefined;
    this.historicalZoneError = '';
    if (!date) {
      if (this.lastChart) {
        this.updateZonePriceLines(this.chartZoneLevels(this.lastChart));
        if (!this.userChartViewportTouched) {
          this.applyChartTimeScaleViewport(this.lastChart.candles.length, this.lastChart.name);
        }
      }
      this.bumpView();
      return;
    }

    this.loadHistoricalZones();
  }

  clearHistoricalZones(): void {
    this.historicalZoneDate = '';
    this.historicalZone = undefined;
    this.historicalZoneError = '';
    if (this.lastChart) {
      this.updateZonePriceLines(this.chartZoneLevels(this.lastChart));
      if (!this.userChartViewportTouched) {
        this.applyChartTimeScaleViewport(this.lastChart.candles.length, this.lastChart.name);
      }
    }
    this.bumpView();
  }

  private loadHistoricalZones(): void {
    const date = this.historicalZoneDate;
    const symbol = this.selectedName;
    if (!date || this.marketKind === 'options') {
      return;
    }

    this.historicalZoneBusy = true;
    this.historicalZoneError = '';
    this.board
      .historicalZones(symbol, date)
      .pipe(
        takeUntilDestroyed(this.destroyRef),
        finalize(() => {
          this.historicalZoneBusy = false;
          this.bumpView();
        }),
      )
      .subscribe({
        next: (zones) => {
          if (!isHistoricalZoneResponseCurrent(
            this.historicalZoneDate, this.selectedName, date, symbol,
          )) {
            return;
          }
          if (
            this.lastChart?.candles.length &&
            historicalSessionLogicalRange(this.lastChart.candles, date) === null
          ) {
            this.historicalZone = undefined;
            this.historicalZoneError =
              `Zones exist for ${date}, but that session is not in the loaded chart history.`;
            this.bumpView();
            return;
          }
          this.historicalZone = zones;
          if (this.lastChart) {
            this.updateZonePriceLines(zones);
            this.focusChartOnTradeDate(date);
          }
          this.bumpView();
        },
        error: (err: HttpErrorResponse) => {
          if (!isHistoricalZoneResponseCurrent(
            this.historicalZoneDate, this.selectedName, date, symbol,
          )) {
            return;
          }
          const body = err.error as { message?: string } | null;
          this.historicalZone = undefined;
          this.historicalZoneError =
            body?.message ?? 'Historical zones are unavailable for this date.';
          this.bumpView();
        },
      });
  }

  private focusChartOnTradeDate(tradeDate: string): void {
    if (!this.tvChart || !this.lastChart?.candles.length) {
      return;
    }
    const range = historicalSessionLogicalRange(this.lastChart.candles, tradeDate);
    if (!range) {
      return;
    }
    this.userChartViewportTouched = true;
    this.setChartLogicalRange(range);
  }

  chartDataRangeLabel(): string {
    const candles = this.lastChart?.candles;
    if (!candles?.length) {
      return '';
    }
    const tf = this.timeframes.find((t) => t.id === this.chartInterval);
    const sessions = sessionStartBars(candles).length;
    const first = istDateTime(candles[0].time, false);
    const last = istDateTime(candles[candles.length - 1].time, false);
    if (this.chartInterval === 'day') {
      return `${tf?.label ?? 'Daily'} · ${candles.length} trading days · ${first} – ${last}`;
    }
    const sessionNote =
      sessions <= 1
        ? this.chartFullHistoryPending
          ? ' · loading prior sessions…'
          : ' · only today’s session — try Daily for months, or Refresh'
        : ` · ${sessions} session(s)`;
    return `${tf?.label ?? this.chartInterval} · ${candles.length} bars${sessionNote} · ${first} – ${last}`;
  }

  activeTimeframeHint(): string {
    return this.timeframes.find((t) => t.id === this.chartInterval)?.hint ?? '';
  }

  /** IST window of the rightmost (forming) intraday candle, e.g. 14:35 – 14:40 */
  formingCandleWindowLabel(): string {
    const candles = this.lastChart?.candles;
    if (!candles?.length || this.chartInterval === 'day') {
      return '';
    }
    const stepMin = chartStepMinutes(this.chartInterval);
    const tail =
      [...candles].reverse().find((c) => isValidIntradayBarTime(c.time)) ?? candles[candles.length - 1];
    const nowSec = Math.floor(Date.now() / 1000);
    const nowBucket = istSessionBucketStart(nowSec, stepMin);
    const tailBucket = istSessionBucketStart(tail.time, stepMin);
    const sessionOpen = isIstCashSessionOpen(nowSec);
    const activeBucket =
      sessionOpen && isValidIntradayBarTime(nowBucket) && nowBucket >= tailBucket ? nowBucket : tailBucket;
    return `${istDateTime(activeBucket, false)} – ${istDateTime(activeBucket + stepMin * 60, false)}`;
  }

  chartHistoryStatusLabel(): string {
    if (this.chartNoValidData) {
      return 'NO_VALID_DATA';
    }
    const hasCandles = !!this.lastChart?.candles?.length;
    if (!hasCandles) {
      return '';
    }
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      const tail = this.lastChart?.candles?.at(-1);
      if (!hasCandles && this.brokerDhanDisplayPrimary) {
        return 'Market closed · loading Dhan history (one request — wait ~3 min if rate-limited)';
      }
      if (tail && !isValidIntradayBarTime(tail.time)) {
        return 'Market closed · history stale';
      }
      return 'Market closed';
    }
    if (
      !this.brokerDhanDisplayPrimary
      && (!this.brokerConnected
        || this.otpRequested
        || (this.selected && !symbolHasVerifiedQuote(this.selected)))
    ) {
      return 'Placeholder — configure Dhan credentials or m.Stock OTP for live candles';
    }
    if (this.brokerDhanDisplayPrimary && this.selected && !symbolHasVerifiedQuote(this.selected)) {
      return 'Loading Dhan market data…';
    }
    if (this.chartStreamReceiving) {
      return 'Live · stream';
    }
    if (this.chartRefreshPending) {
      return this.chartPaintedFromCache ? 'Cached · refreshing…' : 'Refreshing…';
    }
    if (this.chartFullHistoryPending || (this.chartBusy && hasCandles)) {
      return this.chartPaintedFromCache ? 'Cached · updating history…' : 'Updating history…';
    }
    if (this.chartPaintedFromCache) {
      return 'Cached';
    }
    return this.chartStreamReceiving ? 'Live · stream' : 'Live';
  }

  chartHistoryStatusKind(): string {
    const label = this.chartHistoryStatusLabel();
    if (label === 'NO_VALID_DATA') {
      return 'no-valid-data';
    }
    if (label.startsWith('Cached ·')) {
      return 'cached-updating';
    }
    if (label === 'Cached') {
      return 'cached';
    }
    if (label.includes('Updating') || label.includes('Refreshing')) {
      return 'updating';
    }
    if (label === 'Live' || label === 'Live · stream') {
      return 'live';
    }
    if (label === 'Market closed') {
      return 'cached';
    }
    return '';
  }

  chartViewModeLabel(): string {
    return this.chartViewMode === 'max' ? 'Max chart' : 'Chart';
  }

  clearDrawings(): void {
    this.drawings = [];
    this.selectedDrawingId = '';
    this.saveDrawings();
    this.renderDrawings();
  }

  setDrawTool(tool: DrawTool): void {
    this.drawTool = this.drawTool === tool ? 'none' : tool;
    this.trendFrom = undefined;
    this.drawingStatus =
      this.drawTool === 'hline'
        ? 'Click the chart to place a horizontal line'
        : this.drawTool === 'trend'
          ? 'Click the first point, then the second — line extends across the chart'
          : '';
    this.bumpView();
  }

  cancelDrawing(): void {
    this.drawTool = 'none';
    this.trendFrom = undefined;
    this.drawingStatus = '';
    this.bumpView();
  }

  toggleIndicator(kind: IndicatorKind): void {
    if (this.activeIndicators.has(kind)) {
      this.activeIndicators.delete(kind);
    } else {
      this.activeIndicators.add(kind);
    }
    this.activeIndicators = new Set(this.activeIndicators);
    saveChartIndicatorPrefs(this.activeIndicators);
    // RSI pane margins can nudge LW layout — keep the current time window.
    const kept = this.captureVisibleLogicalRange();
    this.applyIndicatorLayout();
    this.updateIndicators();
    if (kept) {
      this.setChartLogicalRange(kept);
    }
    queueMicrotask(() => this.syncChartHostSize(false));
    this.bumpView();
  }

  indicatorActive(kind: IndicatorKind): boolean {
    return this.activeIndicators.has(kind);
  }

  selectDrawing(id: string): void {
    this.selectedDrawingId = this.selectedDrawingId === id ? '' : id;
    this.renderDrawings();
  }

  deleteSelectedDrawing(): void {
    if (!this.selectedDrawingId) {
      return;
    }
    this.drawings = this.drawings.filter((drawing) => drawing.id !== this.selectedDrawingId);
    this.selectedDrawingId = '';
    this.saveDrawings();
    this.renderDrawings();
  }

  goLive(): void {
    if (!this.tvChart) {
      return;
    }
    clearChartViewport(this.chartRequestKey());
    this.userChartViewportTouched = false;
    this.tvChart.timeScale().applyOptions({
      barSpacing: CHART_TIME_SCALE_DEFAULTS.barSpacing,
      minBarSpacing: CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
      rightOffset: CHART_TIME_SCALE_DEFAULTS.rightOffset,
    });
    const bars = this.lastChart?.candles.length ?? 0;
    const name = this.lastChart?.name ?? this.selectedName;
    if (bars > 0) {
      this.applyChartTimeScaleViewport(bars, name);
    } else {
      // No bars yet — ensure right edge is at the last bar (never use scrollToRealTime
      // because the chart uses compressed LW timestamps that differ from real Unix time).
      const last = (this.lastChart?.candles.length ?? 1) - 1;
      if (last >= 0) {
        this.setChartLogicalRange({
          from: Math.max(0, last - 120),
          to: last + CHART_TIME_SCALE_DEFAULTS.rightOffset,
        });
      }
    }
  }

  tvSymbol(name: string): string {
    const map: Record<string, string> = {
      NIFTY: 'NSE:NIFTY',
      SENSEX: 'BSE:SENSEX',
      BANKNIFTY: 'NSE:BANKNIFTY',
      FINNIFTY: 'NSE:CNXFINANCE',
    };
    return map[name] ?? `NSE:${name}`;
  }

  openTradeTicketFromStock(row: SymbolSnapshot, side: ManualTransactionType): void {
    if (!symbolIsTradeReady(row)) {
      this.tradeTicketGuardMessage =
        row.zonesVerified === false
          ? `${row.name}: Sabo zones (B1/B2/S1/S2) are not verified — wait for zone refresh or pick another symbol.`
          : `${row.name}: live quote not verified — finish broker login or refresh the board.`;
      return;
    }
    this.tradeTicketGuardMessage = '';
    this.tradeTickets.open(
      contextFromStock(row, side, manualExecutionFromAppMode(this.executionMode)),
    );
    this.bumpView();
  }

  openTradeTicketFromOption(contract: OptionContract, side: ManualTransactionType): void {
    const sameContract =
      this.openedOption?.strike === contract.strike &&
      this.openedOption?.side === contract.side &&
      this.openedOption?.underlying === contract.underlying &&
      this.openedOption?.expiry === contract.expiry;
    const tradingSymbol = sameContract ? this.lastChart?.tradingSymbol : undefined;
    this.tradeTickets.open(
      contextFromOption(
        contract,
        side,
        tradingSymbol,
        manualExecutionFromAppMode(this.executionMode),
      ),
    );
    this.bumpView();
  }

  openTradeTicketForChart(side: ManualTransactionType): void {
    if (!this.selected) {
      return;
    }
    if (this.marketKind === 'options') {
      if (this.optionsChartTradeEnabled()) {
        this.openTradeTicketFromOption(this.openedOption!, side);
      }
      return;
    }
    this.openTradeTicketFromStock(this.selected, side);
  }

  openTradeTicketFromPickerStock(
    row: { name: string; last: number | null },
    side: ManualTransactionType,
  ): void {
    const onBoard = this.boardData?.symbols.find((s) => s.name === row.name);
    if (onBoard) {
      this.openTradeTicketFromStock(onBoard, side);
      this.closePicker();
      return;
    }
    this.board
      .ensureSymbol(row.name)
      .pipe(take(1))
      .subscribe({
        next: (snap) => {
          this.openTradeTicketFromStock(snap, side);
          this.closePicker();
        },
      });
  }

  openTradeTicketFromPickerOption(contract: OptionContract, side: ManualTransactionType): void {
    this.openTradeTicketFromOption(contract, side);
    this.closePicker();
  }

  openTradeTicketFromPaperPosition(position: PaperPosition): void {
    const kind = normalizeInstrumentType(position.instrumentType);
    let instrumentType: 'STOCK' | 'OPTION' | 'FUTURE' = 'STOCK';
    if (kind === InstrumentKind.Future) {
      instrumentType = 'FUTURE';
    } else if (kind === InstrumentKind.Option) {
      instrumentType = 'OPTION';
    }
    const underlying = (position.underlying || position.symbol).trim();
    const side: ManualTransactionType = position.direction === 'LONG' ? 'SELL' : 'BUY';
    this.tradeTickets.open({
      instrumentType,
      displayName: position.symbol,
      exchange: tradeTicketExchange(instrumentType, underlying),
      symbol: position.symbol,
      underlying,
      transactionType: side,
      ltp: position.currentPrice,
      previousClose: position.entryPrice,
      executionMode: 'PAPER',
    });
    this.bumpView();
  }

  select(symbol: SymbolSnapshot): void {
    if (this.centerView !== 'trades' && this.centerView !== 'strategies') {
      this.centerView = 'market';
    }
    const instrumentChanged = this.pendingChartName !== symbol.name;
    this.selectedName = symbol.name;
    this.selected = symbol;
    this.pendingChartName = symbol.name;
    if (instrumentChanged) {
      this.prepareChartInstrumentSwitch();
      this.ensureChartLiveWatch();
    }
    if (this.tradePanelTab === 'paper' && !this.isIndex(symbol.name)) {
      this.zoneBacktestReload.next();
    }
    if (this.centerView === 'market') {
      this.persistNavigationHash();
    }
    this.scheduleChartLoad(true);
    if (this.historicalZoneDate) {
      this.historicalZone = undefined;
      this.loadHistoricalZones();
    }
    this.bumpView();
  }

  /** Drop chart instance + in-memory series; keeps host div for remount. */
  private teardownChartInstance(): void {
    if (this.viewportPersistTimer) {
      clearTimeout(this.viewportPersistTimer);
      this.viewportPersistTimer = null;
    }
    this.tvChart?.remove();
    this.tvChart = undefined;
    this.candleSeries = undefined;
    this.chartResize?.disconnect();
    this.chartResize = undefined;
    this.zonePriceLines = [];
    this.indicatorSeries.clear();
    this.bollingerSeries = undefined;
    this.rsiSeries = undefined;
    this.drawingPriceLines.clear();
    this.drawingTrendSeries.clear();
    this.lastIndicatorCandleKey = '';
    this.sessionMarkerKey = '';
    this.lastAppliedChartKey = '';
    this.userChartViewportTouched = false;
    this.suppressViewportPersist = false;
  }

  private markChartApplied(): void {
    this.lastAppliedChartKey = this.chartRequestKey();
    if (this.lastChart?.candles?.length) {
      this.chartNoValidData = false;
    }
  }

  private clearChartCachesForKey(requestKey: string): void {
    this.chartDataCache.delete(requestKey);
    this.chartPersistence.remove(requestKey);
  }

  /** Dhan HTTP success with `candles: []` — wipe LW series and per-key caches (no keep-prior). */
  private clearChartForEmptyDhanApiResponse(
    data: ChartResponse,
    requestKey: string,
    previousBarCount: number,
  ): void {
    console.error('[CHART-CLEARED-BY-EMPTY-API]', {
      symbol: data.name,
      interval: this.chartInterval,
      previousBarCount,
      chartSource: data.chartSource,
    });
    snapshotChartIngress('clearChartForEmptyDhanApi', [], 'API_RESPONSE');
    this.clearChartCachesForKey(requestKey);
    this.chartPaintedFromCache = false;
    this.chartNoValidData = true;
    this.chartBusy = false;
    this.chartRefreshPending = false;
    this.chartFullHistoryPending = false;
    this.lastChart = { ...data, candles: [] };
    this.lastChartIngressSource = 'API_RESPONSE';
    if (this.candleSeries && this.tvChart) {
      this.lwSetData([], 'clearChartForEmptyDhanApi', 'API_RESPONSE');
      this.updateZonePriceLines(this.chartZoneLevels(data));
      this.updateSessionMarkers({ ...data, candles: [] });
      this.updateIndicators();
      this.markChartApplied();
    }
    this.bumpView();
  }

  private prepareChartInstrumentSwitch(): void {
    this.flushChartViewportPersist();
    this.loadedChartName = '';
    this.chartBusy = false;
    this.chartPollInFlight = false;
    this.chartFullHistoryPending = false;
    this.chartPaintedFromCache = false;
    this.chartNoValidData = false;
    this.chartRefreshPending = false;
    this.crosshairCandle = undefined;
    this.teardownChartInstance();
    this.lastChart = undefined;
    const cacheKey = this.chartRequestKey();
    const cached = this.chartSnapshotForKey(cacheKey);
    if (cached?.candles.length) {
      const cacheSource = this.chartCacheIngressSource(cacheKey);
      snapshotChartIngress('teardownChart:reloadCache', cached.candles, cacheSource);
      this.chartPaintedFromCache = true;
      this.ngZone.runOutsideAngular(() => {
        this.applyChartData(cached, true, false, cacheSource);
      });
    }
  }

  /** Never merge candles from a different instrument or timeframe (options use contract key, not underlying). */
  private chartCandlesPriorForMerge(): ChartBar[] {
    const key = this.chartRequestKey();
    const cached = this.chartSnapshotForKey(key)?.candles ?? [];
    if (this.lastChart?.candles.length && this.lastAppliedChartKey === key) {
      return this.lastChart.candles;
    }
    return cached;
  }

  private chartSnapshotForKey(key: string): ChartResponse | null {
    const symbolKey = key.split('|')[0]?.trim().toUpperCase() ?? '';
    const matchesSymbol = (data: ChartResponse | null | undefined): boolean =>
      !symbolKey || !data?.name?.trim()
        ? !!data?.candles.length
        : data.name.trim().toUpperCase() === symbolKey;
    const memory = this.chartDataCache.get(key);
    if (memory?.candles.length && matchesSymbol(memory)) {
      if (this.chartCacheDriftsFromBoard(symbolKey, memory)) {
        this.chartDataCache.delete(key);
        this.chartPersistence.remove(key);
      } else {
        return memory;
      }
    }
    if (memory && !matchesSymbol(memory)) {
      this.chartDataCache.delete(key);
    }
    const persisted = this.chartPersistence.load(key);
    if (persisted?.candles.length && matchesSymbol(persisted)) {
      if (this.chartCacheDriftsFromBoard(symbolKey, persisted)) {
        this.chartDataCache.delete(key);
        this.chartPersistence.remove(key);
        return null;
      }
      this.chartDataCache.set(key, { ...persisted, candles: [...persisted.candles] });
      return persisted;
    }
    return null;
  }

  private chartCacheIngressSource(key: string): ChartCandleIngressSource {
    const memory = this.chartDataCache.get(key);
    if (memory?.candles.length) {
      return 'IN_MEMORY_CACHE';
    }
    const persisted = this.chartPersistence.load(key);
    if (persisted?.candles.length) {
      return 'LOCAL_STORAGE';
    }
    return 'CHART_CACHE';
  }

  /** Drop stale offline chart after Dhan token/auth fixes (was ~25.4k vs live ~25.8k). */
  private chartCacheDriftsFromBoard(symbolKey: string, cached: ChartResponse): boolean {
    const interval = this.chartInterval;
    if (chartSeriesHasInvalidIntradayBars(cached.candles, interval)) {
      return true;
    }
    const row =
      this.selected?.name?.toUpperCase() === symbolKey
        ? this.selected
        : this.boardData?.symbols.find((s) => s.name.toUpperCase() === symbolKey);
    if (!row || row.last <= 0 || !cached.candles.length) {
      return false;
    }
    const tail = cached.candles[cached.candles.length - 1];
    const tailSession = istParts(tail.time).dateKey;
    const needSession = lastTradedSessionDateKey();
    if (tailSession < needSession) {
      return true;
    }
    const ref = tail.close > 0 ? tail.close : cached.last;
    if (ref <= 0) {
      return false;
    }
    return Math.abs(row.last - ref) / row.last > 0.006;
  }

  private rememberChartCache(key: string, data: ChartResponse): void {
    if (!data.candles.length) {
      return;
    }
    const symbolKey = key.split('|')[0]?.trim().toUpperCase() ?? '';
    if (symbolKey && data.name?.trim().toUpperCase() !== symbolKey) {
      return;
    }
    const existing = this.chartDataCache.get(key);
    if (
      existing
      && (isDhanChartSource(existing.chartSource) !== isDhanChartSource(data.chartSource)
        || isPlatformChartSource(existing.chartSource) !== isPlatformChartSource(data.chartSource))
    ) {
      this.chartDataCache.delete(key);
      this.chartPersistence.remove(key);
    }
    if (isPlatformChartSource(data.chartSource)) {
      this.chartDataCache.set(key, { ...data, candles: [...data.candles] });
      this.chartPersistence.save(key, data);
      if (this.chartDataCache.size > this.chartCacheMax) {
        const oldest = this.chartDataCache.keys().next().value;
        if (oldest) {
          this.chartDataCache.delete(oldest);
        }
      }
      return;
    }
    if (!isDhanChartSource(data.chartSource)) {
      if (!this.brokerDhanDisplayPrimary) {
        this.chartDataCache.set(key, { ...data, candles: [...data.candles] });
      }
      if (this.chartDataCache.size > this.chartCacheMax) {
        const oldest = this.chartDataCache.keys().next().value;
        if (oldest) {
          this.chartDataCache.delete(oldest);
        }
      }
      return;
    }
    this.chartDataCache.set(key, { ...data, candles: [...data.candles] });
    this.chartPersistence.save(key, data);
    if (this.chartDataCache.size <= this.chartCacheMax) {
      return;
    }
    const oldest = this.chartDataCache.keys().next().value;
    if (oldest) {
      this.chartDataCache.delete(oldest);
    }
  }

  private mergeChartPayload(
    prior: ChartBar[],
    incoming: ChartResponse,
    opts?: { fullHistory?: boolean },
  ): ChartResponse {
    const inc = incoming.candles;
    if (this.optionsChartTradeEnabled()) {
      return { ...incoming, candles: [...inc] };
    }
    if (isDhanChartSource(incoming.chartSource)) {
      snapshotChartIngress('mergeChartPayload:dhanPassthrough', inc, 'API_RESPONSE');
      return { ...incoming, candles: [...inc] };
    }
    if (opts?.fullHistory && inc.length >= 40 && inc.length >= prior.length) {
      return { ...incoming, candles: [...inc] };
    }
    const merged = mergeChartCandlesStable(prior, inc);
    if (inc.length < 8 && prior.length >= 24 && merged.length < prior.length) {
      const out = {
        ...incoming,
        candles: mergeChartCandlesStable(prior, inc),
        last: incoming.last > 0 ? incoming.last : prior.at(-1)?.close ?? incoming.last,
      };
      snapshotChartIngress('mergeChartPayload:smallIncKeepPrior', out.candles, 'MERGE_CHART_PAYLOAD');
      return out;
    }
    const out = {
      ...incoming,
      candles: merged,
    };
    snapshotChartIngress('mergeChartPayload:stableMerge', out.candles, 'MERGE_CHART_PAYLOAD');
    return out;
  }

  private shouldRemountChart(prior: ChartBar[], merged: ChartBar[]): boolean {
    if (!merged.length) {
      return false;
    }
    if (!prior.length) {
      return true;
    }
    if (chartCandlesTailOnlyChange(prior, merged)) {
      return false;
    }
    return prior[0].time !== merged[0].time || prior.length !== merged.length;
  }

  selectIndex(name: string): void {
    const row = this.boardData?.symbols.find((s) => s.name === name);
    if (row) {
      this.select(row);
      return;
    }
    this.selectedName = name;
    this.pendingChartName = name;
    if (this.marketKind === 'options') {
      this.optionUnderlying = name;
      this.ensureOptionExpiry();
    }
  }

  isIndex(name: string): boolean {
    return this.indexTabs.includes(name);
  }

  tone(row: SymbolSnapshot | null | undefined): 'up' | 'down' | 'flat' {
    return rowTone(row);
  }

  indexRow(name: string): SymbolSnapshot | undefined {
    return this.boardData?.symbols.find((s) => s.name === name);
  }

  selling(): SymbolSnapshot[] {
    return this.railLists.selling;
  }

  buying(): SymbolSnapshot[] {
    return this.railLists.buying;
  }

  ranged(): SymbolSnapshot[] {
    return this.railLists.ranged;
  }

  badgeClass(mark: PressureMark): string {
    if (mark === 'BUYING') {
      return 'badge buy';
    }
    if (mark === 'SELLING') {
      return 'badge sell';
    }
    return 'badge range';
  }

  lastVs(symbol: SymbolSnapshot): string {
    const zone =
      symbol.last >= symbol.b1 ? 'above B1' : symbol.last <= symbol.s1 ? 'below S1' : 'between S1–B1';
    if (this.optionsChartTradeEnabled()) {
      return `option premium · ${symbol.name} underlying ${symbol.last.toFixed(2)}`;
    }
    return zone;
  }

  private apply(data: BoardResponse): void {
    const layoutKey = this.boardLayoutRevision(data.symbols);
    const layoutChanged = layoutKey !== this.lastAppliedLayoutKey || this.state !== 'ready';
    const feedChanged = data.feed !== this.lastAppliedFeed;
    const recovering = this.state === 'error';

    this.ingestBoard(data);

    if (!data.symbols.length) {
      this.state = 'empty';
      this.selected = null;
      this.lastAppliedLayoutKey = layoutKey;
      this.lastAppliedFeed = data.feed;
      this.bumpView();
      return;
    }

    const wasLoading = this.state === 'loading';
    if (this.state === 'error' || this.state === 'loading' || recovering) {
      this.state = 'ready';
    }
    // If this is the first successful board response, the chart-pane DOM
    // (#chartHost) is now being rendered for the first time (it was hidden
    // behind @if(state !== 'loading')).  Re-run setupChartHostVisibility after
    // Angular has flushed the DOM (rAF guarantees a full paint cycle has
    // occurred) so the IntersectionObserver is attached and chartHostVisible
    // gets set correctly.
    if ((wasLoading || recovering) && this.centerView === 'market') {
      requestAnimationFrame(() => {
        this.setupChartHostVisibility();
        this.scheduleChartLoad();
      });
    }
    if ((wasLoading || recovering) && this.marketKind === 'options' && this.centerView === 'market') {
      this.ensureOptionExpiry();
      this.refreshOptionContractRails();
      this.requestOptionChainReload();
    }
    if ((wasLoading || recovering) && this.brokerConnected) {
      this.prefetchActiveIndexOptionChainInBackground();
    }

    if (this.selected?.name && this.lastChart?.candles.length) {
      const sym = this.selected.name.toUpperCase();
      if (
        this.lastChart.name.toUpperCase() === sym
        && this.chartCacheDriftsFromBoard(sym, this.lastChart)
      ) {
        const cacheKey = this.chartRequestKey();
        this.chartDataCache.delete(cacheKey);
        this.chartPersistence.remove(cacheKey);
        if (this.centerView === 'market' && !this.chartBusy) {
          this.scheduleChartLoad();
        }
      }
    }

    let selectionChanged = false;
    const symbolPick = consumeMarketSymbolPick();
    const pickRow =
      symbolPick != null
        ? this.boardData?.symbols.find((s) => s.name.toUpperCase() === symbolPick)
        : undefined;

    if (pickRow) {
      if (this.selected?.name !== pickRow.name) {
        this.select(pickRow);
        selectionChanged = true;
      } else {
        Object.assign(this.selected, pickRow);
      }
    } else {
      const preferred = this.marketKind === 'options' ? this.optionUnderlying : this.selectedName;
      const preferredRow =
        this.boardData?.symbols.find((s) => s.name === preferred) ?? this.boardData!.symbols[0];
      selectionChanged = this.selected?.name !== preferredRow.name;
      if (this.selected?.name === preferredRow.name) {
        Object.assign(this.selected, preferredRow);
      } else {
        this.selected = preferredRow;
        this.selectedName = preferredRow.name;
        this.pendingChartName = preferredRow.name;
      }
    }

    if (layoutChanged || feedChanged) {
      this.lastAppliedLayoutKey = layoutKey;
      this.lastAppliedFeed = data.feed;
      this.applyBrokerMessageFromBoardFeed(data);
      if (layoutChanged) {
        this.refreshOptionContractRails();
      }
    }

    if (
      this.centerView === 'market'
      && this.candleSeries
      && !this.chartPollInFlight
      && !this.chartBusy
    ) {
      this.ngZone.runOutsideAngular(() => {
        this.syncLiveChart();
      });
    }

    if (layoutChanged || selectionChanged) {
      this.scheduleChartLoad();
    }

    this.bumpView();
  }

  private bumpView(): void {
    this.cdr.markForCheck();
  }

  ngAfterViewInit(): void {
    performance.mark('twb-ngAfterViewInit');
    this.setupChartHostVisibility();
    this.hydrateChartFromStorageEarly();
    this.scheduleChartLoad();
  }

  private hydrateChartFromStorageEarly(): void {
    if (!this.shouldPollChartHost()) {
      return;
    }
    const key = this.chartRequestKey();
    const snap = this.chartSnapshotForKey(key);
    if (!snap?.candles.length) {
      return;
    }
    const cacheSource = this.chartCacheIngressSource(key);
    snapshotChartIngress('hydrateChartFromStorageEarly', snap.candles, cacheSource);
    this.chartPaintedFromCache = true;
    this.ngZone.runOutsideAngular(() => {
      this.applyChartData(snap, true, false, cacheSource);
    });
    this.bumpView();
  }

  private scheduleChartLoad(force = false): void {
    if (!this.shouldPollChartHost()) {
      // [CHART-0] silent skip — only log at loadChart entry to avoid console spam on every poll
      return;
    }
    const key = this.chartRequestKey();
    const hasInstrument =
      (this.marketKind === 'options' &&
        (this.optionsChartMode === 'underlying' || !!this.openedOption)) ||
      !!this.pendingChartName;
    if (!hasInstrument || (!force && key === this.loadedChartName)) {
      return;
    }
    if (!force && this.chartBusy) {
      if (this.loadedChartName === key) {
        return;
      }
      this.chartBusy = false;
      this.chartPollInFlight = false;
    }
    cancelAnimationFrame(this.chartLoadFrame);
    this.chartLoadFrame = requestAnimationFrame(() => {
      this.chartLoadFrame = 0;
      const host = this.chartHost?.nativeElement;
      const instrumentReady =
        (this.marketKind === 'options' &&
          (this.optionsChartMode === 'underlying' || !!this.openedOption)) ||
        !!this.pendingChartName;
      if (!host || !instrumentReady || this.chartRequestKey() !== key) {
        // [CHART-0] rAF guard: host/instrument/key changed between schedule and callback
        console.log('[CHART-0] scheduleChartLoad rAF guard exit', {
          hasHost: !!host,
          instrumentReady,
          keyStillMatches: this.chartRequestKey() === key,
          key,
        });
        return;
      }
      if (!force && this.chartBusy) {
        return;
      }
      if (host.clientWidth < 16 || host.clientHeight < 16) {
        // Container not sized yet — retry on next animation frame
        this.scheduleChartLoad(force);
        return;
      }
      if (!force && key === this.loadedChartName) {
        return;
      }
      this.loadChart(this.pendingChartName, this.chartInterval);
    });
  }

  private ingestBoard(data: BoardResponse): void {
    const rev = this.boardSymbolsRevision(data.symbols);
    if (!this.boardData) {
      this.boardData = {
        counts: data.counts,
        updatedAt: data.updatedAt,
        feed: data.feed,
        symbols: data.symbols.map((symbol) => ({ ...symbol })),
      };
      this.boardSymbolsRev = rev;
      this.lastRailLayoutKey = this.boardLayoutRevision(data.symbols);
      this.refreshRailLists();
      this.marketBreadth.setCounts(data.counts);
      return;
    }

    this.boardData.counts = data.counts;
    this.marketBreadth.setCounts(data.counts);
    this.boardData.updatedAt = data.updatedAt;
    this.boardData.feed = data.feed;
    const existingByName = new Map(this.boardData.symbols.map((symbol) => [symbol.name, symbol]));
    this.boardData.symbols = data.symbols.map((incoming) => {
      const existing = existingByName.get(incoming.name);
      if (existing) {
        Object.assign(existing, incoming);
        return existing;
      }
      return { ...incoming };
    });
    if (rev !== this.boardSymbolsRev) {
      this.boardSymbolsRev = rev;
    }
    const railLayoutKey = this.boardLayoutRevision(data.symbols);
    if (railLayoutKey !== this.lastRailLayoutKey) {
      this.lastRailLayoutKey = railLayoutKey;
      this.refreshRailLists();
    }
  }

  private boardSymbolsRevision(symbols: SymbolSnapshot[]): string {
    return symbols
      .map(
        (symbol) =>
          `${symbol.name}:${symbol.mark}:${symbol.last}:${symbol.b2}:${symbol.b1}:${symbol.s}:${symbol.s1}:${symbol.s2}:${symbol.tightRange}:${symbol.quoteVerified ?? ''}:${symbol.zonesVerified ?? ''}:${symbol.zoneSource ?? ''}:${symbol.quoteQuality ?? ''}:${symbol.quoteTimestamp ?? ''}`,
      )
      .join('|');
  }

  /** Zones and membership only — live quotes update via ingestBoard / syncLiveChart. */
  private boardLayoutRevision(symbols: SymbolSnapshot[]): string {
    return symbols
      .map(
        (symbol) =>
          `${symbol.name}:${symbol.mark}:${symbol.b2}:${symbol.b1}:${symbol.s}:${symbol.s1}:${symbol.s2}:${symbol.tightRange}`,
      )
      .join('|');
  }

  private refreshRailLists(): void {
    const symbols = this.boardData?.symbols ?? [];
    this.railLists.selling = symbols
      .filter((symbol) => symbol.mark === 'SELLING' && symbolPressureRailEligible(symbol))
      .sort((a, b) => a.last - a.s1 - (b.last - b.s1));
    this.railLists.buying = symbols
      .filter((symbol) => symbol.mark === 'BUYING' && symbolPressureRailEligible(symbol))
      .sort((a, b) => b.last - b.b1 - (a.last - a.b1));
    this.railLists.ranged = symbols.filter(
      (symbol) => symbol.mark === 'RANGE BOUND' && symbolPressureRailEligible(symbol),
    );
  }

  symbolLastDisplay(row: SymbolSnapshot | null | undefined): number | null {
    return pressureRailDisplayLast(row);
  }

  symbolChangePercent(row: SymbolSnapshot | null | undefined): number | null {
    if (!row) return null;
    const last = this.symbolLastDisplay(row);
    if (last == null || row.previousClose == null || row.previousClose === 0) return null;
    return ((last - row.previousClose) / row.previousClose) * 100;
  }

  /**
   * Box wrapper so that @if works correctly even when changePercent === 0.
   * (0 is falsy in JS; `{v:0}` is always truthy so the badge renders.)
   */
  symbolChangePctBox(row: SymbolSnapshot | null | undefined): { v: number } | null {
    const pct = this.symbolChangePercent(row);
    return pct === null ? null : { v: pct };
  }

  symbolQuoteQualityLabel(row: SymbolSnapshot | null | undefined): string {
    return quoteQualityLabel(row?.quoteQuality);
  }

  symbolQuoteQualityClass(row: SymbolSnapshot | null | undefined): string {
    return quoteQualityCssClass(row?.quoteQuality);
  }

  selectedQuoteQualityLabel(): string {
    return quoteQualityLabel(this.selected?.quoteQuality);
  }

  selectedQuoteQualityClass(): string {
    return quoteQualityCssClass(this.selected?.quoteQuality);
  }

  selectedQuoteQualityLive(): boolean {
    return quoteQualityShowCheck(this.selected?.quoteQuality);
  }

  symbolQuoteFreshnessLabel(row: SymbolSnapshot | null | undefined): string {
    return symbolQuoteFreshness(row);
  }

  selectedQuoteFreshnessLabel(): string {
    return symbolQuoteFreshness(this.selected);
  }

  private pickerRowLast(symbol: SymbolSnapshot): number | null {
    return boardSymbolDisplayLast(symbol);
  }

  private shouldReplacePaperAgent(snapshot: PaperAgentSnapshot): boolean {
    const current = this.paperAgent;
    if (!current) {
      return true;
    }
    if (snapshot.updatedAt !== current.updatedAt) {
      return true;
    }
    if (snapshot.state !== current.state || snapshot.running !== current.running) {
      return true;
    }
    if (snapshot.totalPnl !== current.totalPnl || snapshot.positions.length !== current.positions.length) {
      return true;
    }
    return (
      (snapshot.recentDecisions?.length ?? 0) !== (current.recentDecisions?.length ?? 0) ||
      (snapshot.messages?.length ?? 0) !== (current.messages?.length ?? 0)
    );
  }

  private applyBrokerMessageFromBoardFeed(data: BoardResponse): void {
    let next = this.brokerMessage;
    if (data.feed.includes('session expired')) {
      if (preserveBrokerOtpEntry(data.feed, this.otpRequested, this.brokerBusy)) {
        next = 'OTP sent. Enter the code below and click Submit OTP.';
      } else if (!this.otpRequested && !this.brokerBusy) {
        next = 'Session expired. Click Request OTP, then submit the new code.';
      }
    } else if (data.feed.includes('quotes empty')) {
      next = 'Connected but quotes empty. Wait for market hours or reconnect with Request OTP.';
    } else if (this.brokerConnected && !this.otpRequested && !this.brokerBusy) {
      next = 'Connected. Live market prices active.';
    } else if (data.feed.includes('awaiting broker login') && !this.otpRequested && !this.brokerBusy) {
      this.onBrokerProviderChange();
      next = this.brokerMessage;
    }
    if (next !== this.brokerMessage) {
      this.brokerMessage = next;
    }
  }

  private loadChart(name: string, interval: string): void {
    // [CHART-0] gate: logs the reason if we exit early so "white pane" can be traced
    // without opening source — just check the console for the last [CHART-0] line.
    if (!this.shouldPollChartHost()) {
      console.log('[CHART-0] loadChart skipped — shouldPollChartHost=false', {
        centerView: this.centerView,
        chartHostVisible: this.chartHostVisible,
        appState: this.state,
        name,
      });
      return;
    }
    const host = this.chartHost?.nativeElement;
    if (!host) {
      console.error('[CHART-0] loadChart skipped — chartHost element missing (ViewChild not resolved)');
      return;
    }
    const requestKey = this.chartRequestKey();
    console.log('[CHART-0] loadChart START', {
      name,
      interval,
      requestKey,
      host: { w: host.clientWidth, h: host.clientHeight },
      marketKind: this.marketKind,
    });
    const cachedSnapshot = this.chartSnapshotForKey(requestKey);

    // ── Step 0: instant first paint from memory/localStorage cache ────────────
    const cacheOkForStep0 =
      !!cachedSnapshot?.candles.length &&
      (isPlatformChartSource(cachedSnapshot.chartSource) ||
        (this.brokerDhanDisplayPrimary && isDhanChartSource(cachedSnapshot.chartSource)));
    if (cacheOkForStep0 && !this.lastChart?.candles?.length) {
      const cacheSource = this.chartCacheIngressSource(requestKey);
      snapshotChartIngress('loadChart:step0Cache', cachedSnapshot.candles, cacheSource);
      this.ngZone.runOutsideAngular(() => {
        this.applyChartData(cachedSnapshot, true, false, cacheSource);
      });
      this.bumpView();
    }

    this.chartNoValidData = false;
    this.chartBusy = true;
    this.chartFullHistoryPending = true;
    this.loadedChartName = requestKey;
    this.optionChartError = '';
    if (cachedSnapshot?.candles.length || this.lastChart?.candles?.length) {
      this.chartPaintedFromCache = true;
    }

    this.ensureChartLiveWatch();

    // ── Step 1: fast request (1-2 sessions) → first visible paint ─────────────
    // Options charts have no fast path; also skip fast for daily charts.
    const canUseFast =
      this.marketKind !== 'options' && interval !== 'day';

    // Helper: apply a background history response to the visible chart without remount.
    const applyBgHistory = (data: ChartResponse, isDeepFull: boolean): void => {
      if (requestKey !== this.chartRequestKey()) {
        return;
      }
      const row = this.selected?.name === name ? this.selected : this.indexRow(name);
      const allowIndexFallback = this.marketKind !== 'options' && !!row;
      // Use valid bars (open > 0). Zero-price bars from BuildSyntheticIntraday when
      // snap.Last = 0 would otherwise pass the length check but be dropped by normalizeChartCandles.
      const hasValidBars = data.candles.some((c) => (c.open ?? 0) > 0);
      const payload =
        hasValidBars || !allowIndexFallback ? data : this.fallbackChart(name, row!);
      const mergePrior = this.chartCandlesPriorForMerge();
      const mergedPayload = this.mergeChartPayload(mergePrior, payload, {
        fullHistory: isDeepFull && this.isIndex(name),
      });
      snapshotChartIngress(`httpResponse:${isDeepFull ? 'full' : 'mid'}`, mergedPayload.candles, 'MERGE_CHART_PAYLOAD');
      const remount =
        this.lastAppliedChartKey !== requestKey ||
        this.shouldRemountChart(mergePrior, mergedPayload.candles);
      this.ngZone.runOutsideAngular(() => {
        // bgMerge=true → never destroys the painted chart; uses setData only.
        this.applyChartData(mergedPayload, remount, /* bgMerge= */ true, 'MERGE_CHART_PAYLOAD');
      });
      this.rememberChartCache(requestKey, mergedPayload);
      if (isDeepFull) {
        this.chartBusy = false;
        this.chartRefreshPending = false;
        this.chartFullHistoryPending = false;
        this.chartPaintedFromCache = false;
      }
      this.bumpView();
    };

    const loadDeepFullHistory = (): void => {
      // ── Stage 3: deep full history (12 sessions) ─────────────────────────────
      performance.mark('twb-fullHistoryRequest-start');
      this.chartRequest(name, interval, 'full').subscribe({
        next: (data) => {
          performance.mark('twb-fullHistoryRequest-end');
          performance.measure('twb-chart-full-load', 'twb-fullHistoryRequest-start', 'twb-fullHistoryRequest-end');
          applyBgHistory(data, true);
        },
        error: () => {
          // Deep full failed — not critical, mid history already visible.
          this.chartBusy = false;
          this.chartRefreshPending = false;
          this.chartFullHistoryPending = false;
          const row = this.selected?.name === name ? this.selected : this.indexRow(name);
          if (requestKey === this.chartRequestKey() && row && this.marketKind !== 'options' && !this.lastChart?.candles.length) {
            this.ngZone.runOutsideAngular(() => {
              this.applyChartData(this.fallbackChart(name, row), true, false, 'UNKNOWN');
            });
          } else if (!this.lastChart?.candles.length) {
            this.loadedChartName = '';
          }
          if (this.marketKind === 'options' && this.openedOption && !this.lastChart?.candles.length) {
            this.optionChartError = `No live ${this.brokerDisplayName} quote for ${this.openedOption.label}. Try another expiry or strike, or reconnect the broker.`;
          }
          this.scheduleChartLoad();
          this.bumpView();
        },
      });
    };

    const loadMidHistory = (): void => {
      // ── Stage 2: mid history (5-6 sessions) → merge silently ─────────────────
      performance.mark('twb-midHistoryRequest-start');
      this.chartRequest(name, interval, 'mid').subscribe({
        next: (data) => {
          performance.mark('twb-midHistoryRequest-end');
          performance.measure('twb-chart-mid-load', 'twb-midHistoryRequest-start', 'twb-midHistoryRequest-end');
          applyBgHistory(data, false);
          loadDeepFullHistory();
        },
        error: () => {
          if (requestKey === this.chartRequestKey()) {
            loadDeepFullHistory();
          }
        },
      });
    };

    const marketClosed = !isIstCashSessionOpen(Math.floor(Date.now() / 1000));
    // Off-hours indices: fast paint from disk/cache first, then optional full history (not one 35s blocking call).
    const dhanOffHoursIndex =
      this.brokerDhanDisplayPrimary && marketClosed && this.isIndex(name);

    const applyInitialChartPayload = (data: ChartResponse): void => {
      if (requestKey !== this.chartRequestKey()) {
        return;
      }
      const row = this.selected?.name === name ? this.selected : this.indexRow(name);
      const hasValidBars = data.candles.some((c) => (c.open ?? 0) > 0);
      const payload =
        hasValidBars || !row || this.brokerDhanDisplayPrimary ? data : this.fallbackChart(name, row);
      const mergePrior = this.chartCandlesPriorForMerge();
      const mergedPayload = this.mergeChartPayload(mergePrior, payload);
      const remount =
        this.lastAppliedChartKey !== requestKey ||
        this.shouldRemountChart(mergePrior, mergedPayload.candles);
      this.ngZone.runOutsideAngular(() => {
        this.applyChartData(mergedPayload, remount, false, 'MERGE_CHART_PAYLOAD');
      });
      this.rememberChartCache(requestKey, mergedPayload);
      this.chartBusy = false;
      this.chartRefreshPending = false;
      this.chartFullHistoryPending = false;
      this.chartPaintedFromCache = false;
      this.bumpView();
    };

    const dhanOffHoursChartError = (): void => {
      const row = this.selected?.name === name ? this.selected : this.indexRow(name);
      if (requestKey === this.chartRequestKey() && row && this.marketKind !== 'options' && !this.lastChart?.candles.length) {
        this.ngZone.runOutsideAngular(() => {
          this.applyChartData(this.fallbackChart(name, row), true, false, 'UNKNOWN');
        });
      } else if (!this.lastChart?.candles?.length) {
        this.loadedChartName = '';
      }
      this.chartBusy = false;
      this.chartRefreshPending = false;
      this.chartFullHistoryPending = false;
      this.bumpView();
    };

    if (dhanOffHoursIndex) {
      performance.mark('twb-fastRequest-start');
      this.chartRequest(name, interval, 'fast').subscribe({
        next: (data) => {
          applyInitialChartPayload(data);
          if (requestKey !== this.chartRequestKey()) {
            return;
          }
          if (data.candles.some((c) => (c.open ?? 0) > 0)) {
            performance.mark('twb-fullHistoryRequest-start');
            this.chartRequest(name, interval, 'full').subscribe({
              next: (full) => applyBgHistory(full, true),
              error: () => {
                this.chartFullHistoryPending = false;
                this.bumpView();
              },
            });
          }
        },
        error: () => {
          if (requestKey !== this.chartRequestKey()) {
            return;
          }
          performance.mark('twb-fullHistoryRequest-start');
          this.chartRequest(name, interval, 'full').subscribe({
            next: (data) => applyInitialChartPayload(data),
            error: () => dhanOffHoursChartError(),
          });
        },
      });
    } else if (canUseFast) {
      // Fire fast first; when it returns and paints, then kick off the background full load.
      performance.mark('twb-fastRequest-start');
      const continueAfterFast = (): void => {
        if (requestKey !== this.chartRequestKey()) {
          return;
        }
        loadMidHistory();
      };
      this.chartRequest(name, interval, 'fast').subscribe({
        next: (data) => {
          performance.mark('twb-fastRequest-end');
          performance.measure('twb-chart-fast-load', 'twb-fastRequest-start', 'twb-fastRequest-end');
          if (requestKey !== this.chartRequestKey()) {
            return;
          }
          const row = this.selected?.name === name ? this.selected : this.indexRow(name);
          // Check for valid prices, not just non-empty. Zero-price bars pass length>0
          // but are dropped by normalizeChartCandles(open>0) → white pane.
          const hasValidBars = data.candles.some((c) => (c.open ?? 0) > 0);
          const payload =
            hasValidBars || !row ? data : this.fallbackChart(name, row);
          const mergePrior = this.chartCandlesPriorForMerge();
          const mergedPayload = this.mergeChartPayload(mergePrior, payload);
          const remount =
            this.lastAppliedChartKey !== requestKey ||
            this.shouldRemountChart(mergePrior, mergedPayload.candles);
          this.ngZone.runOutsideAngular(() => {
            this.applyChartData(mergedPayload, remount, false, 'MERGE_CHART_PAYLOAD');
          });
          this.rememberChartCache(requestKey, mergedPayload);
          this.bumpView();
          continueAfterFast();
        },
        error: () => {
          if (requestKey !== this.chartRequestKey()) {
            return;
          }
          continueAfterFast();
        },
      });
    } else {
      // Options / daily: skip fast, go straight to full (no mid stage needed).
      loadDeepFullHistory();
    }
  }

  /** Warm BANKNIFTY / FINNIFTY / SENSEX server cache after broker connect (NIFTY usually loads first). */
  private prefetchIndexChartsInBackground(): void {
    if (!this.brokerConnected) {
      return;
    }
    const active = this.marketKind === 'options' ? this.optionUnderlying : this.pendingChartName || this.selectedName;
    for (const indexName of this.indexTabs.filter((n) => n !== active)) {
      this.prefetchIndexSpotChart(indexName);
    }
  }

  /** Same key `chartRequestKey()` builds once this index is active (options spot uses `|spot`). */
  private indexSpotChartCacheKey(indexName: string): string {
    const name = indexName.toUpperCase();
    return this.marketKind === 'options'
      ? `${name}|spot|${this.chartInterval}`
      : `${name}|${this.chartInterval}`;
  }

  private prefetchIndexSpotChart(indexName: string): void {
    const key = this.indexSpotChartCacheKey(indexName);
    if (this.chartSnapshotForKey(key)?.candles.some((c) => (c.open ?? 0) > 0)) {
      return;
    }
    this.board
      .chart(indexName.toUpperCase(), this.chartInterval, 'fast')
      .pipe(catchError(() => EMPTY), take(1))
      .subscribe((data) => {
        if (data.candles.some((c) => (c.open ?? 0) > 0)) {
          this.rememberChartCache(key, data);
        }
      });
  }

  /** Hover / press on an index tab: start chain + spot chart fetch before the click lands. */
  prefetchIndexOnIntent(name: string): void {
    const index = name.toUpperCase();
    const now = Date.now();
    if (now - (this.hoverPrefetchCooldown.get(`index:${index}`) ?? 0) < 4_000) {
      return;
    }
    this.hoverPrefetchCooldown.set(`index:${index}`, now);
    if (this.marketKind === 'options' && index !== this.optionUnderlying) {
      this.prefetchActiveIndexOptionChainInBackground(index);
    }
    this.prefetchIndexSpotChart(index);
  }

  /** Per-symbol cooldown to avoid flooding on rapid mouse movement over the board list. */
  private readonly hoverPrefetchCooldown = new Map<string, number>();

  /**
   * Prefetch fast chart data on hover so the chart paints instantly on click.
   * Called from (mouseenter) on board stock rows in both buying and selling rails.
   * No-ops when: symbol is already selected, already cached, or cooldown active.
   */
  prefetchChartOnHover(name: string): void {
    if (!name) return;
    const sym = name.toUpperCase();
    // Skip if this is already the displayed chart
    if (sym === (this.pendingChartName || this.selectedName)?.toUpperCase()) return;
    // Skip if already cached with valid bars (Step 0 will paint immediately on click)
    const cacheKey = `${sym}|${this.chartInterval}`;
    const existing = this.chartSnapshotForKey(cacheKey);
    if (existing?.candles?.some((c) => (c.open ?? 0) > 0)) return;
    // Per-symbol cooldown: only prefetch once every 8s
    const now = Date.now();
    const lastFetch = this.hoverPrefetchCooldown.get(sym) ?? 0;
    if (now - lastFetch < 8_000) return;
    this.hoverPrefetchCooldown.set(sym, now);
    // Fire fast request silently — no spinner, no state change
    this.chartRequest(sym, this.chartInterval, 'fast')
      .pipe(catchError(() => EMPTY), take(1))
      .subscribe((data) => {
        if (data.candles.some((c) => (c.open ?? 0) > 0)) {
          this.rememberChartCache(cacheKey, data);
        }
      });
  }

  /** SignalR watch key: option label, options spot, or board symbol for the active chart. */
  private chartLiveWatchName(): string {
    if (this.optionsChartTradeEnabled() && this.openedOption) {
      return this.openedOption.label;
    }
    if (this.marketKind === 'options' && this.optionsChartMode === 'underlying') {
      return this.optionUnderlying || this.pendingChartName;
    }
    return this.pendingChartName || this.selectedName;
  }

  private ensureChartLiveWatch(): void {
    const watch = this.chartLiveWatchName();
    if (!watch || this.centerView !== 'market') {
      return;
    }
    void this.chartLive.syncWatch(watch, this.chartInterval).catch(() => {
      this.chartStreamReceiving = false;
      this.bumpView();
    });
  }

  /** ~1s client tick: options premium or board LTP into the forming candle (all market charts). */
  private syncActiveChartLiveTick(): boolean {
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      return false;
    }
    if (this.optionsChartTradeEnabled()) {
      return this.syncOptionLiveChart();
    }
    return this.syncLiveChartFromBoard();
  }

  private boardRowForActiveChart(): SymbolSnapshot | null {
    const watch = this.chartLiveWatchName();
    if (!watch) {
      return this.selected;
    }
    const fromBoard = this.boardData?.symbols.find(
      (s) => s.name.toUpperCase() === watch.toUpperCase(),
    );
    if (fromBoard) {
      return fromBoard;
    }
    if (this.selected?.name.toUpperCase() === watch.toUpperCase()) {
      return this.selected;
    }
    return null;
  }

  private applyChartLiveUpdate(update: ChartLiveUpdate): void {
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      return;
    }
    if (!this.candleSeries || !this.lastChart?.candles.length) {
      return;
    }
    const chartName = this.optionsChartTradeEnabled()
      ? (this.lastChart.name ?? this.openedOption?.label ?? '')
      : this.chartLiveWatchName();
    if (!update.name || !chartName || update.name.toUpperCase() !== chartName.toUpperCase()) {
      return;
    }
    if (update.interval !== this.chartInterval) {
      return;
    }

    snapshotChartIngress('applyChartLiveUpdate:enter', this.lastChart.candles);

    const candles = this.lastChart.candles;
    const dhanLive =
      update.formingPatchOnly === true
      || isDhanChartSource(update.chartSource)
      || isDhanChartSource(this.lastChart.chartSource);

    if (dhanLive) {
      const stepMin = chartStepMinutes(this.chartInterval);
      const nowSec = Math.floor(Date.now() / 1000);
      const nowBucket = istSessionBucketStart(nowSec, stepMin);
      const tail = candles[candles.length - 1];
      const tailBucket = istSessionBucketStart(tail.time, stepMin);
      if (tailBucket < nowBucket) {
        return;
      }
      const before = [...candles];
      const patched = patchFormingBarFromLtp(tail, update.last);
      candles[candles.length - 1] = patched;
      if (!assertHistoricalBarsUnchanged(before, candles)) {
        console.error('[CHART-DHAN] live patch altered closed candles — ignored');
        candles[candles.length - 1] = tail;
        return;
      }
      this.lwUpdate(this.toTvCandlePoint(patched), 'applyChartLiveUpdate:dhanPatch', 'PATCH_FORMING_BAR');
    } else {
      const rawBar = {
        time: update.bar.time,
        open: Number(update.bar.open),
        high: Number(update.bar.high),
        low: Number(update.bar.low),
        close: Number(update.bar.close),
      };
      const bar = this.optionsChartTradeEnabled() ? rawBar : clampIntradayBarWicks(rawBar, this.chartInterval);
      const stepMin = chartStepMinutes(this.chartInterval);
      const nowSec = Math.floor(Date.now() / 1000);
      const nowBucket = istSessionBucketStart(nowSec, stepMin);
      const barBucket = istSessionBucketStart(bar.time, stepMin);
      const alignedBar = { ...bar, time: barBucket };

      if (!dhanLive) {
        this.rollFormingBarOnClock(update.last, candles);
      }

      const tail = candles[candles.length - 1];
      const tailBucket = istSessionBucketStart(tail.time, stepMin);

      if (barBucket < tailBucket) {
        // Broker still broadcasting the previous bucket — do not repaint a closed candle.
      } else if (barBucket > tailBucket) {
        if (!isValidIntradayBarTime(alignedBar.time)) {
          logIntradayBarReject('applyChartLiveUpdate/push', alignedBar.time);
        } else {
          candles.push(alignedBar);
          snapshotChartIngress('applyChartLiveUpdate:pushBar', [...candles]);
          this.lwUpdate(this.toTvCandlePoint(alignedBar), 'applyChartLiveUpdate:pushBar', 'MARKET_CHART');
        }
      } else if (barBucket === tailBucket && tailBucket >= nowBucket) {
        const merged = {
          ...alignedBar,
          open: tail.open > 0 ? tail.open : alignedBar.open,
          high: Math.max(tail.high, alignedBar.high),
          low: Math.min(tail.low, alignedBar.low),
        };
        candles[candles.length - 1] = merged;
        this.lwUpdate(this.toTvCandlePoint(merged), 'applyChartLiveUpdate:mergeTail', 'MARKET_CHART');
      }
    }

    snapshotChartIngress('applyChartLiveUpdate:final', candles);

    if (!this.optionsChartTradeEnabled() && this.selected?.name === update.name) {
      this.selected.last = update.last;
      this.selected.b2 = update.b2;
      this.selected.b1 = update.b1;
      this.selected.s = update.s;
      this.selected.s1 = update.s1;
      this.selected.s2 = update.s2;
    }
    if (this.optionsChartTradeEnabled() && this.openedOption) {
      this.openedOption.last = update.last;
    }
    this.lastChart = {
      ...this.lastChart,
      last: update.last,
      b2: update.b2,
      b1: update.b1,
      s: update.s,
      s1: update.s1,
      s2: update.s2,
      candles: [...candles],
    };
    this.updateZonePriceLines(this.chartZoneLevels(this.lastChart));
    this.updateIndicators();
  }

  private chartRequest(
    name: string,
    interval: string,
    depth: 'fast' | 'mid' | 'full' = 'full',
  ): Observable<ChartResponse> {
    if (this.marketKind === 'options' && this.optionsChartMode === 'underlying') {
      return this.board.chart(this.optionUnderlying, interval, depth === 'mid' ? 'full' : depth);
    }
    if (this.marketKind === 'options' && this.openedOption) {
      return this.board.optionChart(this.openedOption, interval);
    }
    return this.board.chart(name, interval, depth);
  }

  private chartRequestKey(): string {
    let instrument = this.pendingChartName;
    if (this.marketKind === 'options' && this.optionsChartMode === 'underlying') {
      instrument = `${this.optionUnderlying}|spot`;
    } else if (this.marketKind === 'options' && this.openedOption) {
      instrument = `${this.openedOption.underlying}|${this.openedOption.expiry}|${this.openedOption.strike}|${this.openedOption.side}`;
    }
    return `${instrument}|${this.chartInterval}`;
  }

  displayLast(): number | null {
    if (this.optionsChartTradeEnabled()) {
      const spot = this.indexRow(this.openedOption?.underlying ?? '')?.last ?? 0;
      const raw = this.openedOption?.last ?? this.lastChart?.last ?? 0;
      if (raw <= 0) {
        return null;
      }
      if (spot > 0 && (raw > spot * 0.22 || Math.abs(raw - spot) / spot < 0.02)) {
        return null;
      }
      return raw;
    }
    const chartClose = this.lastChart?.candles.at(-1)?.close ?? 0;
    const chartMatchesSelection =
      this.lastChart?.name?.toUpperCase() === this.selectedName?.toUpperCase();
    if (
      this.selected
      && isCatalogPlaceholderPrice(this.selected)
      && chartClose > 0
      && chartMatchesSelection
    ) {
      return chartClose;
    }
    const fromBoard = boardSymbolDisplayLast(this.selected);
    if (fromBoard != null) {
      const sessionOpen = isIstCashSessionOpen(Math.floor(Date.now() / 1000));
      if (sessionOpen && this.selected?.quoteQuality === 'VerifiedLive') {
        return fromBoard;
      }
      return boardDisplayLast(
        fromBoard,
        chartClose,
        this.isIndex(this.selectedName),
        sessionOpen,
        this.selected?.quoteQuality,
      );
    }
    return null;
  }

  /** Sabo lines: hidden until verified; show loading hint while broker history loads. */
  zoneLevelStatus(): 'ready' | 'loading' | 'unavailable' {
    const row = this.selected;
    if (!row) {
      return 'unavailable';
    }
    if (row.zonesVerified) {
      return 'ready';
    }
    if (this.brokerConnected && symbolBoardPriceReady(row)) {
      return 'loading';
    }
    return 'unavailable';
  }

  zoneLevelStatusHint(): string {
    switch (this.zoneLevelStatus()) {
      case 'ready':
        return `Sabo levels from ${this.selected?.zoneSource || 'broker'} · safe for zone trades`;
      case 'loading':
        return 'Loading yesterday + today open from broker — B1/B2/S1/S2/S appear in ~1–3 min (NIFTY/SENSEX first)';
      default:
        return 'Connect m.Stock (OTP) and wait for daily OHLC — we never show guess levels';
    }
  }

  displayOpen(): number {
    if (this.optionsChartTradeEnabled()) {
      return (
        this.lastChart?.todayOpen ??
        this.openedOption?.previousClose ??
        this.lastChart?.candles.at(-1)?.open ??
        0
      );
    }
    return this.selected?.todayOpen ?? this.lastChart?.todayOpen ?? 0;
  }

  /**
   * Merge + sanitize incoming chart candles.
   * Falls back to normalize-only when the strict sanitizer (weekday filter + open>0 guard)
   * would empty the entire dataset — avoids a silent blank chart.
   *
   * [CHART-1] diagnostic: logs raw/merged counts and warns on sanitize fallback.
   */
  private resolveChartCandlesForApply(
    data: ChartResponse,
    prev: ChartBar[],
    remount: boolean,
  ): ChartBar[] {
    if (this.optionsChartTradeEnabled()) {
      const optionCandles = sanitizeOptionChartCandles(data.candles, this.chartInterval);
      logChartDatasetPipelineStep('6_frontend_resolveChartCandlesForApply', optionCandles);
      return optionCandles;
    }
    const dhanFaithful = isDhanChartSource(data.chartSource);
    const platformFaithful = isPlatformChartSource(data.chartSource);
    const merged = remount || dhanFaithful || platformFaithful
      ? data.candles
      : mergeChartCandlesStable(prev, data.candles);
    console.log('[CHART-1] resolveChartCandlesForApply', {
      symbol: data.name,
      rawCount: data.candles.length,
      mergePrevCount: prev.length,
      mergedCount: merged.length,
      remount,
      interval: this.chartInterval,
      firstBar: merged[0],
      lastBar: merged.at(-1),
    });
    const isMcxCommodity = MCX_COMMODITY_SYMBOLS.has((data.name ?? '').toUpperCase());
    let candles = sanitizeChartCandles(merged, this.chartInterval, { dhanFaithful, platformFaithful, isMcxCommodity });
    if (!candles.length && merged.length) {
      if (dhanFaithful && prev.length) {
        const priorClean = sanitizeChartCandles(prev, this.chartInterval, { dhanFaithful: true });
        if (priorClean.length) {
          console.warn('[CHART-1] Dhan incoming empty/invalid — using sanitized prior only', {
            mergedCount: merged.length,
            priorCount: prev.length,
            keptCount: priorClean.length,
          });
          return priorClean;
        }
        console.warn('[CHART-1] Dhan prior poisoned — dropping cache', { priorCount: prev.length });
        this.chartPersistence.remove(this.chartRequestKey());
        return [];
      }
      console.warn('[CHART-1] sanitize emptied ALL bars — using normalize-only fallback', {
        mergedCount: merged.length,
        interval: this.chartInterval,
        firstBar: merged[0],
        lastBar: merged.at(-1),
      });
      candles = filterIntradayToAllowedSession(normalizeChartCandles(merged));
    }
    if (merged.length >= 8 && candles.length < merged.length - 2) {
      console.warn('[CHART-1] dropped poisoned bars after sanitize — clearing cached chart', {
        mergedCount: merged.length,
        keptCount: candles.length,
      });
      this.chartPersistence.remove(this.chartRequestKey());
    }
    const row =
      this.boardData?.symbols.find(
        (s) => s.name.toUpperCase() === (data.name ?? '').toUpperCase(),
      ) ?? (this.selected?.name?.toUpperCase() === data.name?.toUpperCase() ? this.selected : undefined);
    const sessionOpen = isIstCashSessionOpen(Math.floor(Date.now() / 1000));
    const anchor = data.last > 0 ? data.last : row?.last ?? 0;
    candles = rescaleLastTradedSessionToAnchor(
      candles,
      anchor,
      this.chartInterval,
      sessionOpen,
      row?.quoteQuality,
    );
    console.log('[CHART-1] resolved', { candleCount: candles.length });
    logChartDatasetPipelineStep('6_frontend_resolveChartCandlesForApply', candles);
    return candles;
  }

  /**
   * @param data      New chart payload to apply.
   * @param remount   Force a full chart rebuild (destroy + recreate DOM).
   * @param bgMerge   True when this is a background history merge after first paint.
   *                  Prevents `mountChart` even when `remount` would normally be true —
   *                  uses `replaceChartSeries` (setData only) instead. Requires both
   *                  `candleSeries` AND `tvChart` to be alive — otherwise falls through
   *                  to a full mount so we never skip the very first chart creation.
   */
  private applyChartData(
    data: ChartResponse,
    remount: boolean,
    bgMerge = false,
    ingressSource: ChartCandleIngressSource = 'UNKNOWN',
  ): void {
    const watch = this.chartLiveWatchName();
    if (watch && data.name.toUpperCase() !== watch.toUpperCase()) {
      return;
    }
    const requestKey = this.chartRequestKey();
    if (this.lastAppliedChartKey && this.lastAppliedChartKey !== requestKey) {
      remount = true;
      bgMerge = false;
    }
    if (this.lastChart && this.lastChart.name !== data.name) {
      remount = true;
      bgMerge = false; // symbol changed: full remount required
    }
    // For background merges (progressive history), never destroy the painted chart.
    // Fall through to replaceChartSeries (setData) which is fast and viewport-safe.
    // Require a live tvChart — candleSeries alone is not enough (avoids skipping first mount).
    if (bgMerge && this.candleSeries && this.tvChart) {
      remount = false;
    }

    const prev =
      !remount &&
      this.lastChart?.name === data.name &&
      this.lastAppliedChartKey === requestKey
        ? (this.lastChart?.candles ?? [])
        : [];
    logChartDatasetPipelineStep('5_frontend_httpChartResponse_raw', data.candles);
    snapshotChartIngress('applyChartData:httpRaw', data.candles, 'API_RESPONSE');
    const candles = this.resolveChartCandlesForApply(data, prev, remount);
    snapshotChartIngress('applyChartData:afterResolve', candles, ingressSource);
    const payload: ChartResponse = { ...data, candles };

    if (remount || !this.candleSeries || !this.tvChart || !candles.length) {
      if (!candles.length) {
        const previousBarCount = this.lastChart?.candles?.length ?? 0;
        if (isDhanChartSource(data.chartSource) && data.candles.length === 0) {
          this.clearChartForEmptyDhanApiResponse(data, requestKey, previousBarCount);
          return;
        }
        console.warn('[CHART-1] no chart candles after resolve; skip mount', {
          symbol: data.name,
          rawCount: data.candles.length,
          bgMerge,
          hasSeries: !!this.candleSeries,
          hasTvChart: !!this.tvChart,
        });
        return;
      }
      this.chartNoValidData = false;
      console.log('[CHART-2] mountChart called', { remount, bgMerge, count: candles.length });
      this.chartNoValidData = false;
      this.lastChart = { ...payload, candles: [...candles] };
      this.lastChartIngressSource = ingressSource;
      this.mountChart(payload, ingressSource);
      return;
    }

    if (!prev.length) {
      // prev is empty but candleSeries + tvChart are live — treat as first data-set load.
      console.log('[CHART-2] mountChart called (prev empty, series/chart alive)', { count: candles.length, bgMerge });
      this.chartNoValidData = false;
      this.lastChart = { ...payload, candles: [...candles] };
      this.lastChartIngressSource = ingressSource;
      this.mountChart(payload, ingressSource);
      return;
    }

    this.chartNoValidData = false;
    if (chartCandlesTailOnlyChange(prev, candles)) {
      const from = firstChangedCandle(prev, candles);
      const tvCandles = this.toTvCandles(candles);
      console.log('[CHART-5] tail-only update', { updateCount: tvCandles.length - from, from, totalBars: candles.length });
      for (let i = from; i < tvCandles.length; i++) {
        this.lwUpdate(tvCandles[i], `applyChartData:tailOnly@index${i}`, ingressSource);
      }
      this.lastChart = { ...payload, candles: [...candles] };
      this.lastChartIngressSource = ingressSource;
      this.updateZonePriceLines(this.chartZoneLevels(payload));
      this.updateIndicators();
      this.syncLiveChart();
      this.markChartApplied();
      return;
    }

    console.log('[CHART-5] replaceChartSeries path', { prevBars: prev.length, newBars: candles.length, bgMerge });
    this.lastChartIngressSource = ingressSource;
    this.replaceChartSeries(payload, bgMerge, ingressSource);
    this.syncLiveChart();
    this.markChartApplied();
  }

  /** Wall-clock roll at 09:20, 09:25, … without waiting for the next broker packet. */
  private rollFormingBarOnClock(liveLast: number, candles = this.lastChart?.candles): boolean {
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      return false;
    }
    if (isDhanChartSource(this.lastChart?.chartSource) && this.chartStreamReceiving) {
      return false;
    }
    if (!this.candleSeries || !candles?.length || liveLast <= 0) {
      return false;
    }
    const synced = syncLiveCandle(candles, liveLast, this.chartInterval);
    if (!synced?.isNew) {
      return false;
    }
    candles.push(synced.bar);
    snapshotChartIngress('rollFormingBarOnClock:newBar', candles);
    this.lwUpdate(this.toTvCandlePoint(synced.bar), 'rollFormingBarOnClock', 'ROLL_FORMING_BAR');
    return true;
  }

  private paintSyncedLiveCandle(
    synced: NonNullable<ReturnType<typeof syncLiveCandle>>,
    candles: ChartBar[],
  ): void {
    if (!isValidIntradayBarTime(synced.bar.time)) {
      logIntradayBarReject('paintSyncedLiveCandle', synced.bar.time);
      return;
    }
    if (synced.isNew) {
      candles.push(synced.bar);
      snapshotChartIngress('paintSyncedLiveCandle:newBar', candles);
    } else {
      candles[candles.length - 1] = synced.bar;
    }
    this.lwUpdate(this.toTvCandlePoint(synced.bar), 'paintSyncedLiveCandle', 'SYNC_LIVE_CANDLE');
  }

  private syncOptionLiveChart(): boolean {
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      return false;
    }
    if (!this.optionsChartTradeEnabled() || !this.candleSeries || !this.lastChart?.candles.length) {
      return false;
    }
    const live = this.openedOption?.last ?? this.lastChart.last ?? 0;
    if (!live || live <= 0) {
      return false;
    }
    const candles = this.lastChart.candles;
    const rolled = this.rollFormingBarOnClock(live, candles);
    const synced = syncLiveCandle(candles, live, this.chartInterval);
    if (!synced) {
      return rolled;
    }
    if (!synced.isNew) {
      this.paintSyncedLiveCandle(synced, candles);
    }
    this.lastChart = { ...this.lastChart, last: live, candles: [...candles] };
    return rolled || !synced.isNew;
  }

  private syncLiveChart(): void {
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      return;
    }
    if (this.optionsChartTradeEnabled()) {
      this.syncOptionLiveChart();
      return;
    }
    this.syncLiveChartFromBoard();
  }

  private syncLiveChartFromBoard(): boolean {
    if (!isIstCashSessionOpen(Math.floor(Date.now() / 1000))) {
      return false;
    }
    if (
      !this.candleSeries ||
      !this.lastChart?.candles.length
    ) {
      return false;
    }
    if (isDhanChartSource(this.lastChart.chartSource) && this.chartStreamReceiving) {
      return false;
    }
    const row = this.boardRowForActiveChart();
    if (!row || row.last <= 0) {
      return false;
    }
    if (!this.brokerConnected && !symbolHasVerifiedQuote(row)) {
      return false;
    }

    const live = row.last;
    if (!live || live <= 0) {
      return false;
    }
    const tailRef = this.lastChart.candles.at(-1)?.close ?? 0;
    if (tailRef > 0 && !isChartLivePriceSane(live, tailRef)) {
      this.chartPersistence.remove(this.chartRequestKey());
      return false;
    }

    const candles = this.lastChart.candles;
    if (isDhanChartSource(this.lastChart.chartSource)) {
      const stepMin = chartStepMinutes(this.chartInterval);
      const nowBucket = istSessionBucketStart(Math.floor(Date.now() / 1000), stepMin);
      const tail = candles[candles.length - 1];
      const tailBucket = istSessionBucketStart(tail.time, stepMin);
      if (tailBucket < nowBucket) {
        return false;
      }
      const before = [...candles];
      const patched = patchFormingBarFromLtp(tail, live);
      if (!assertHistoricalBarsUnchanged(before, [...before.slice(0, -1), patched])) {
        return false;
      }
      candles[candles.length - 1] = patched;
      this.lwUpdate(this.toTvCandlePoint(patched), 'syncLiveChartFromBoard:dhanPatch', 'PATCH_FORMING_BAR');
      if (this.selected?.name === row.name) {
        this.selected.last = live;
      }
      this.lastChart = { ...this.lastChart, last: live, candles: [...candles] };
      this.updateIndicators();
      return true;
    }

    const rolled = this.rollFormingBarOnClock(live, candles);
    const synced = syncLiveCandle(candles, live, this.chartInterval);
    if (!synced) {
      return rolled;
    }
    if (!synced.isNew) {
      this.paintSyncedLiveCandle(synced, candles);
    }
    if (this.selected?.name === row.name) {
      this.selected.last = live;
    }
    this.lastChart = {
      ...this.lastChart,
      last: live,
      b2: row.b2,
      b1: row.b1,
      s: row.s,
      s1: row.s1,
      s2: row.s2,
      candles: [...candles],
    };
    this.updateZonePriceLines(this.chartZoneLevels(this.lastChart));
    this.updateIndicators();
    return rolled || !synced.isNew;
  }

  /** Board row is the source of truth for B1/B2/S/S1/S2 (same formula as chips). */
  private chartZoneLevels(data: ChartResponse): Pick<ChartResponse, 'b2' | 'b1' | 's' | 's1' | 's2'> {
    const row = this.selected?.name === data.name ? this.selected : this.indexRow(data.name);
    return resolveChartZoneLevels(
      data,
      row,
      this.historicalZoneDate,
      this.historicalZone,
    );
  }

  private updateZonePriceLines(zones: Pick<ChartResponse, 'b2' | 'b1' | 's' | 's1' | 's2'>): void {
  const levels = [zones.b2, zones.b1, zones.s, zones.s1, zones.s2];
    if (this.zonePriceLines.length !== 5 || levels.every((px) => px <= 0)) {
      return;
    }
    for (let i = 0; i < this.zonePriceLines.length; i++) {
      const price = levels[i] > 0 ? levels[i] : NaN;
      this.zonePriceLines[i].applyOptions({ price, axisLabelVisible: levels[i] > 0 });
    }
  }

  /**
   * Default zoom: last-N bars for indices, equities, and option premiums so history is not crushed.
   * Day timeframe still uses fitContent.
   */
  private applyChartTimeScaleViewport(barCount: number, symbolName: string): void {
    if (!this.tvChart) {
      return;
    }
    if (this.chartInterval === 'day') {
      this.withViewportPersistSuppressed(() => this.tvChart!.timeScale().fitContent());
      return;
    }
    const sessionOpen = isIstCashSessionOpen(Math.floor(Date.now() / 1000));
    const rightPad = sessionOpen ? CHART_TIME_SCALE_DEFAULTS.rightOffset : 0;
    if (!sessionOpen) {
      this.tvChart.timeScale().applyOptions({ rightOffset: 0 });
    }
    if (barCount <= 6) {
      this.withViewportPersistSuppressed(() => this.tvChart!.timeScale().fitContent());
      return;
    }
    const range = buildDefaultLogicalRange(
      barCount,
      this.chartInterval,
      this.isIndex(symbolName),
      rightPad,
    );
    if (!range) {
      this.withViewportPersistSuppressed(() => this.tvChart!.timeScale().fitContent());
      return;
    }
    const plot = chartPlotWidthFromHost(this.chartHost?.nativeElement?.clientWidth ?? 0);
    const spacing = chartBarSpacingForLogicalSpan(
      plot,
      range.to - range.from,
      CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
    );
    this.tvChart.timeScale().applyOptions({
      barSpacing: spacing,
      minBarSpacing: CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
    });
    this.setChartLogicalRange(range);
  }

  /** Match Lightweight Charts canvas to host. Only refit defaults when explicitly requested and user has not owned the viewport. */
  private syncChartHostSize(refitViewport = false): void {
    const host = this.chartHost?.nativeElement;
    if (!this.tvChart || !host) {
      return;
    }
    const width = host.clientWidth;
    const height = host.clientHeight;
    if (width <= 16 || height <= 16) {
      return;
    }
    this.tvChart.resize(width, height);
    if (!refitViewport || this.userChartViewportTouched) {
      return;
    }
    const bars = this.lastChart?.candles.length ?? 0;
    const name = this.lastChart?.name ?? this.selectedName;
    if (bars > 0) {
      this.applyChartTimeScaleViewport(bars, name);
    }
  }

  private setChartLogicalRange(range: { from: number; to: number }): void {
    if (!this.tvChart) {
      return;
    }
    this.withViewportPersistSuppressed(() => {
      this.tvChart!.timeScale().setVisibleLogicalRange(range);
    });
  }

  private withViewportPersistSuppressed(fn: () => void): void {
    this.suppressViewportPersist = true;
    try {
      fn();
    } finally {
      queueMicrotask(() => {
        this.suppressViewportPersist = false;
      });
    }
  }

  private tryRestoreChartViewport(barCount: number): boolean {
    const key = this.chartRequestKey();
    const saved = loadChartViewport(key);
    if (!isUsableViewportState(saved, barCount)) {
      return false;
    }
    const sessionOpen = isIstCashSessionOpen(Math.floor(Date.now() / 1000));
    const rightPad = sessionOpen ? CHART_TIME_SCALE_DEFAULTS.rightOffset : 0;
    const clamped = clampLogicalRange(saved.from, saved.to, barCount, rightPad);
    if (!clamped) {
      return false;
    }
    if (typeof saved.barSpacing === 'number' && saved.barSpacing > 0) {
      this.tvChart?.timeScale().applyOptions({
        barSpacing: saved.barSpacing,
        minBarSpacing: CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
      });
    } else {
      const plot = chartPlotWidthFromHost(this.chartHost?.nativeElement?.clientWidth ?? 0);
      const spacing = chartBarSpacingForLogicalSpan(
        plot,
        clamped.to - clamped.from,
        CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
      );
      this.tvChart?.timeScale().applyOptions({
        barSpacing: spacing,
        minBarSpacing: CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
      });
    }
    this.userChartViewportTouched = true;
    this.setChartLogicalRange(clamped);
    return true;
  }

  private bindChartViewportPersistence(): void {
    if (!this.tvChart) {
      return;
    }
    const scale = this.tvChart.timeScale();
    this.ngZone.runOutsideAngular(() => {
      scale.subscribeVisibleLogicalRangeChange((range) => {
        if (this.suppressViewportPersist || !range) {
          return;
        }
        this.userChartViewportTouched = true;
        if (this.viewportPersistTimer) {
          clearTimeout(this.viewportPersistTimer);
        }
        this.viewportPersistTimer = setTimeout(() => {
          this.viewportPersistTimer = null;
          this.persistCurrentChartViewport();
        }, 350);
      });
    });
  }

  private persistCurrentChartViewport(): void {
    if (!this.tvChart || this.suppressViewportPersist) {
      return;
    }
    const range = this.tvChart.timeScale().getVisibleLogicalRange?.();
    if (!range || range.to <= range.from) {
      return;
    }
    const barCount = this.lastChart?.candles.length ?? 0;
    const clamped = clampLogicalRange(range.from, range.to, Math.max(barCount, 2));
    if (!clamped) {
      return;
    }
    let barSpacing: number | undefined;
    try {
      barSpacing = this.tvChart.timeScale().options?.()?.barSpacing;
    } catch {
      barSpacing = undefined;
    }
    const state: ChartViewportState = {
      from: clamped.from,
      to: clamped.to,
      barSpacing,
      savedAt: Date.now(),
    };
    saveChartViewport(this.chartRequestKey(), state);
  }

  /** Immediate persist (cancel debounce) before remount / TF / symbol switch / Refresh. */
  private flushChartViewportPersist(): void {
    if (this.viewportPersistTimer) {
      clearTimeout(this.viewportPersistTimer);
      this.viewportPersistTimer = null;
    }
    this.persistCurrentChartViewport();
  }

  private captureVisibleLogicalRange(): { from: number; to: number } | null {
    if (!this.tvChart) {
      return null;
    }
    try {
      const range = this.tvChart.timeScale().getVisibleLogicalRange?.();
      if (!range || range.to <= range.from) {
        return null;
      }
      return { from: range.from, to: range.to };
    } catch {
      return null;
    }
  }

  private chartAxisUnix(lwOrUnix: number): number {
    return this.chartLwTimeMap.lwToUnix.get(lwOrUnix) ?? lwOrUnix;
  }

  private toTvCandlePoint(bar: ChartBar): LwCandlePoint {
    const unix = bar.time;
    let lw = this.chartLwTimeMap.unixToLw.get(unix);
    if (lw == null) {
      const step = chartStepMinutes(this.chartInterval) * 60;
      const priorUnix = [...this.chartLwTimeMap.unixToLw.keys()].sort((a, b) => a - b).at(-1);
      const priorLw = priorUnix != null ? this.chartLwTimeMap.unixToLw.get(priorUnix) : undefined;
      if (priorUnix == null || priorLw == null) {
        lw = unix;
      } else {
        const gap = unix - priorUnix;
        lw = gap > 20 * 60 ? priorLw + step : priorLw + (gap > 0 ? gap : step);
      }
      this.chartLwTimeMap.unixToLw.set(unix, lw);
      this.chartLwTimeMap.lwToUnix.set(lw, unix);
    }
    return {
      time: lw,
      open: Number(bar.open),
      high: Number(bar.high),
      low: Number(bar.low),
      close: Number(bar.close),
    };
  }

  private toTvCandles(candles: ChartResponse['candles']) {
    const { candles: mapped, timeMap } = mapIntradayCandlesToLightweightTimes(
      normalizeChartCandles(candles),
      this.chartInterval,
    );
    this.chartLwTimeMap = timeMap;
    return mapped.map((c) => ({
      time: c.time as number,
      open: Number(c.open),
      high: Number(c.high),
      low: Number(c.low),
      close: Number(c.close),
    }));
  }

  private lwSetData(candles: LwCandlePoint[], caller: string, source: ChartCandleIngressSource): void {
    emergencyLogBeforeLwSetData(candles, caller, source);
    this.lastChartIngressSource = source;
    this.candleSeries!.setData(candles);
  }

  private lwUpdate(bar: LwCandlePoint, caller: string, source: ChartCandleIngressSource): void {
    emergencyLogBeforeLwUpdate(bar, caller, source);
    this.lastChartIngressSource = source;
    this.candleSeries!.update(bar);
  }

  private replaceChartSeries(
    data: ChartResponse,
    bgMerge = false,
    ingressSource: ChartCandleIngressSource = 'UNKNOWN',
  ): void {
    if (!this.candleSeries || !this.tvChart) {
      console.log('[CHART-2] replaceChartSeries → mountChart (no series/chart)', { bgMerge });
      this.mountChart(data, ingressSource);
      return;
    }
    const candles = this.toTvCandles(data.candles);
    logChartDatasetPipelineStep('7_frontend_setData_lightweightCharts', candles as unknown as ChartBar[]);
    console.log('[CHART-5] setData', { count: candles.length, bgMerge, first: candles[0], last: candles.at(-1) });
    if (!candles.length) {
      console.warn('[CHART-5] setData skipped — empty array; remounting');
      this.mountChart(data, ingressSource);
      return;
    }
    snapshotChartIngress('replaceChartSeries:beforeLwSetData', data.candles, ingressSource);
    this.lwSetData(candles, 'replaceChartSeries', ingressSource);
    this.lastChart = { ...data, candles: [...data.candles] };
    this.updateZonePriceLines(this.chartZoneLevels(data));
    this.updateSessionMarkers(data);
    this.markChartApplied();
    // Background history merge must not steal pan/zoom once the user (or a restored viewport) owns it.
    if (bgMerge && this.tvChart && candles.length >= 16 && !this.userChartViewportTouched) {
      queueMicrotask(() => {
        if (!this.userChartViewportTouched) {
          this.applyChartTimeScaleViewport(candles.length, data.name);
        }
      });
    }
    if (bgMerge) {
      // Background history merge: defer indicator recalculation to idle time
      // so the setData re-render completes before we burn the main thread on MA/BB/RSI.
      const candleSnapshot = data.candles;
      const scheduleIndicators = (): void => {
        this.ngZone.runOutsideAngular(() => {
          this.updateIndicators(candleSnapshot, true);
        });
      };
      if (typeof requestIdleCallback === 'function') {
        requestIdleCallback(scheduleIndicators, { timeout: 3_000 });
      } else {
        setTimeout(scheduleIndicators, 0);
      }
    } else {
      this.updateIndicators();
    }
  }

  private fallbackChart(name: string, row: SymbolSnapshot): ChartResponse {
    const stepSec = this.chartInterval === 'minute' ? 60 : this.chartInterval === '15minute' ? 900 : this.chartInterval === '60minute' ? 3600 : this.chartInterval === 'day' ? 86400 : 300;
    const bars = 60;
    const t0 = Math.floor(Date.now() / 1000) - stepSec * bars;
    // Guard: if board row has no price yet (last=0, todayOpen=0) use 100 as placeholder so
    // the generated bars pass the normalizeChartCandles(open>0) filter and the chart mounts.
    const anchorPrice = row.todayOpen > 0 ? row.todayOpen : row.last > 0 ? row.last : 100;
    const tick = Math.max(0.05, anchorPrice * 0.00035);
    let price = anchorPrice;
    const candles = [];
    for (let i = 0; i < bars; i++) {
      const move = (Math.random() * 2 - 1) * tick;
      const open = price;
      const close =
        row.s2 > 0 && row.b2 > 0
          ? Math.min(Math.max(open + move, row.s2 * 0.995), row.b2 * 1.005)
          : Math.max(open + move, 0.05);
      const wick = tick * 0.5;
      candles.push({
        time: t0 + i * stepSec,
        open,
        high: Math.max(open, close) + wick,
        low: Math.min(open, close) - wick,
        close,
      });
      price = close;
    }
    const last = candles.at(-1);
    if (last && row.last > 0) {
      last.close = row.last;
      last.high = Math.max(last.high, row.last);
      last.low = Math.min(last.low, row.last);
    }
    const out = { name, last: row.last, b2: row.b2, b1: row.b1, s: row.s, s1: row.s1, s2: row.s2, candles };
    snapshotChartIngress('fallbackChart:synthetic', out.candles, 'UNKNOWN');
    return out;
  }

  private mountChart(data: ChartResponse, ingressSource: ChartCandleIngressSource = 'UNKNOWN'): void {
    console.log('[CHART] mountChart entered', { symbol: data.name, bars: data.candles.length });
    performance.mark(`twb-mountChart-${data.candles.length}bars`);
    const host = this.chartHost?.nativeElement;
    const tv = (window as unknown as { LightweightCharts?: { createChart: (el: HTMLElement, opts: Record<string, unknown>) => TvChart } }).LightweightCharts;
    if (!host) {
      console.error('[CHART-2] mountChart aborted — chartHost missing');
      return;
    }
    if (!tv) {
      console.error('[CHART-3] mountChart aborted — LightweightCharts not on window (CDN blocked?)');
      return;
    }
    const inDom = typeof document !== 'undefined' && document.contains(host);
    const widthProbe = host.clientWidth;
    const heightProbe = host.clientHeight;
    console.log('[CHART-2] container', { inDom, width: widthProbe, height: heightProbe });
    this.tvChart?.remove();
    this.chartResize?.disconnect();
    this.lastIndicatorCandleKey = '';
    this.sessionMarkerKey = '';
    this.trendFrom = undefined;
    this.zonePriceLines = [];
    this.indicatorSeries.clear();
    this.bollingerSeries = undefined;
    this.rsiSeries = undefined;
    this.drawingPriceLines.clear();
    this.drawingTrendSeries.clear();
    this.crosshairCandle = undefined;
    this.chartLwTimeMap = { unixToLw: new Map(), lwToUnix: new Map() };
    const width = Math.max(host.clientWidth, 320);
    const height = Math.max(host.clientHeight, 360);
    const chartSurface = resolveChartSurfaceFromPalette(resolveThemePalette(this.themeSelection));
    try {
      this.tvChart = tv.createChart(host, {
        width,
        height,
        ...lightweightChartDisplayOptions(chartSurface),
      rightPriceScale: {
        borderColor: chartSurface.chartGrid,
        scaleMargins: { ...CHART_TIME_SCALE_DEFAULTS.scaleMargins },
        minimumWidth: CHART_TIME_SCALE_DEFAULTS.priceScaleMinimumWidth,
      },
      timeScale: {
        borderColor: chartSurface.chartGrid,
        visible: true,
        timeVisible: true,
        secondsVisible: this.chartInterval === 'minute',
        rightOffset: CHART_TIME_SCALE_DEFAULTS.rightOffset,
        barSpacing: CHART_TIME_SCALE_DEFAULTS.barSpacing,
        minBarSpacing: CHART_TIME_SCALE_DEFAULTS.minBarSpacing,
        fixLeftEdge: false,
        fixRightEdge: false,
        tickMarkFormatter: (time: number, tickMarkType: number) => {
          const unix = this.chartAxisUnix(time);
          return this.chartInterval === 'day' || tickMarkType <= 2
            ? istDate(unix)
            : istDateTime(unix, false);
        },
      },
      handleScroll: { mouseWheel: true, pressedMouseMove: true, horzTouchDrag: true, vertTouchDrag: false },
      handleScale: {
        axisPressedMouseMove: { time: true, price: true },
        mouseWheel: true,
        pinch: true,
      },
      localization: {
        locale: 'en-IN',
        timeFormatter: (time: number) => istDateTime(this.chartAxisUnix(time), true),
      },
      });
    } catch (err) {
      console.error('[CHART-3] createChart threw', err);
      this.tvChart = undefined;
      this.candleSeries = undefined;
      return;
    }
    console.log('[CHART-3] createChart success', { width, height });
    this.bindChartResize(host);
    this.candleSeries = this.tvChart.addCandlestickSeries({
      ...CHART_CANDLE_STYLE,
      lastValueVisible: true,
      priceLineVisible: true,
      priceLineWidth: 1,
      priceLineColor: CHART_CANDLE_STYLE.downColor,
    });
    const candles = this.toTvCandles(data.candles);
    console.log('[CHART-4] series created; setData…', { count: candles.length });
    snapshotChartIngress('mountChart:beforeLwSetData', data.candles, ingressSource);
    this.lwSetData(candles, 'mountChart', ingressSource);
    console.log('[CHART-5] setData complete', { count: candles.length });
    const zones = this.chartZoneLevels(data);
    const zoneDefs = this.optionsChartTradeEnabled()
      ? []
      : [
          { price: Number(zones.b2), color: '#238636', title: 'B2' },
          { price: Number(zones.b1), color: '#3fb950', title: 'B1' },
          { price: Number(zones.s), color: '#79b8ff', title: 'S' },
          { price: Number(zones.s1), color: '#f85149', title: 'S1' },
          { price: Number(zones.s2), color: '#da3633', title: 'S2' },
        ];
    const lines = zoneDefs.filter((line) => line.price > 0);
    this.zonePriceLines = [];
    for (const line of lines) {
      this.zonePriceLines.push(
        this.candleSeries.createPriceLine({
          price: line.price,
          color: line.color,
          lineWidth: 2,
          lineStyle: 2,
          axisLabelVisible: true,
          title: line.title,
        }),
      );
    }
    this.createIndicatorSeries();
    // Session markers and drawings are lightweight; apply them synchronously.
    this.updateSessionMarkers(data);
    this.loadDrawings();
    this.renderDrawings();
    this.userChartViewportTouched = false;
    const restored = this.tryRestoreChartViewport(candles.length);
    if (!restored) {
      this.applyChartTimeScaleViewport(candles.length, data.name);
    }
    if (this.historicalZoneDate && this.historicalZone?.name === data.name) {
      this.focusChartOnTradeDate(this.historicalZoneDate);
    }
    this.bindChartViewportPersistence();
    // Resize canvas to host after layout; do not re-apply defaults (would wipe restore/user zoom).
    requestAnimationFrame(() => {
      requestAnimationFrame(() => this.syncChartHostSize(false));
    });
    console.log('[CHART-6] viewport applied', {
      restored,
      canvasesInHost: host.querySelectorAll('canvas').length,
      canvasesInDoc: document.querySelectorAll('.tv-chart canvas').length,
    });
    // Defer heavy indicator math (MAs, BB, RSI) until after the first frame is painted.
    // This lets the chart become interactive immediately while indicators load in the background.
    const candleSnapshot = data.candles;
    const scheduleIndicators = (): void => {
      this.ngZone.runOutsideAngular(() => {
        this.updateIndicators(candleSnapshot, true);
      });
    };
    if (typeof requestIdleCallback === 'function') {
      requestIdleCallback(scheduleIndicators, { timeout: 2_000 });
    } else {
      setTimeout(scheduleIndicators, 0);
    }
    this.tvChart.subscribeClick((param) => this.onChartClick(param));
    // Run the high-frequency crosshair handler OUTSIDE Angular's zone so zone.js does not
    // trigger a full change-detection cycle on every mouse-move pixel while panning.
    // We only re-enter the zone (and call markForCheck) when the displayed bar actually changes.
    const chart = this.tvChart;
    this.ngZone.runOutsideAngular(() => {
      chart.subscribeCrosshairMove((param) => this.onCrosshairMove(param));
      this.syncLiveChart();
    });
    this.markChartApplied();
  }

  private createIndicatorSeries(): void {
    if (!this.tvChart) {
      return;
    }
    const overlay: Partial<Record<IndicatorKind, { color: string; title: string }>> = {
      sma20: { color: '#2962ff', title: 'SMA 20' },
      sma50: { color: '#ab47bc', title: 'SMA 50' },
      ema9: { color: '#ff9800', title: 'EMA 9' },
      ema21: { color: '#00bcd4', title: 'EMA 21' },
    };
    for (const kind of Object.keys(overlay) as IndicatorKind[]) {
      const meta = overlay[kind];
      if (!meta) {
        continue;
      }
      this.indicatorSeries.set(
        kind,
        this.tvChart.addLineSeries({
          color: meta.color,
          lineWidth: 2,
          title: meta.title,
          priceLineVisible: false,
          lastValueVisible: true,
          crosshairMarkerVisible: false,
        }),
      );
    }
    this.bollingerSeries = {
      upper: this.tvChart.addLineSeries({
        color: '#7c3aed',
        lineWidth: 1,
        lineStyle: 2,
        title: 'BB upper',
        priceLineVisible: false,
        lastValueVisible: false,
        crosshairMarkerVisible: false,
      }),
      middle: this.tvChart.addLineSeries({
        color: '#8b5cf6',
        lineWidth: 1,
        title: 'BB 20',
        priceLineVisible: false,
        lastValueVisible: false,
        crosshairMarkerVisible: false,
      }),
      lower: this.tvChart.addLineSeries({
        color: '#7c3aed',
        lineWidth: 1,
        lineStyle: 2,
        title: 'BB lower',
        priceLineVisible: false,
        lastValueVisible: false,
        crosshairMarkerVisible: false,
      }),
    };
    this.rsiSeries = this.tvChart.addLineSeries({
      color: '#e11d48',
      lineWidth: 2,
      title: 'RSI 14',
      priceScaleId: 'rsi',
      priceLineVisible: false,
      lastValueVisible: true,
      crosshairMarkerVisible: false,
    });
    this.tvChart.priceScale('rsi').applyOptions({
      scaleMargins: { top: 0.78, bottom: 0.02 },
      borderVisible: false,
    });
    this.applyIndicatorLayout();
  }

  private applyIndicatorLayout(): void {
    if (!this.tvChart) {
      return;
    }
    const rsiOn = this.activeIndicators.has('rsi14');
    this.tvChart.applyOptions?.({
      rightPriceScale: {
        scaleMargins: { top: 0.08, bottom: rsiOn ? 0.26 : 0.08 },
      },
    });
    this.tvChart.priceScale('rsi').applyOptions({
      visible: rsiOn,
      scaleMargins: { top: 0.78, bottom: 0.02 },
    });
  }

  private updateIndicators(candles = this.lastChart?.candles ?? [], forceNow = false): void {
    const last = candles.at(-1);
    const candleKey = last ? `${candles.length}:${last.close}:${last.high}:${last.low}` : '';
    const activeKey = [...this.activeIndicators].sort().join(',');
    const instrumentKey = this.chartRequestKey();
    const revision = `${instrumentKey}|${activeKey}|${candleKey}`;
    if (revision === this.lastIndicatorCandleKey) {
      return;
    }
    // Throttle live-tick recalcs to max once every 2 seconds to avoid blocking the main thread
    // while the user is trading. Full data loads (candle count changes) always recalculate.
    // Two indices can share a bar count (e.g. 375 × 5m), so an instrument switch is never a tick.
    const now = Date.now();
    const sameInstrument = this.lastIndicatorCandleKey.startsWith(`${instrumentKey}|`);
    const isLiveTick = sameInstrument && candles.length === (this.lastChart?.candles.length ?? 0);
    if (!forceNow && isLiveTick && now - this.lastIndicatorCalcMs < 2_000) {
      return;
    }
    this.lastIndicatorCandleKey = revision;
    this.lastIndicatorCalcMs = now;

    const definitions: Partial<Record<IndicatorKind, { period: number; kind: 'sma' | 'ema' }>> = {
      sma20: { period: 20, kind: 'sma' },
      sma50: { period: 50, kind: 'sma' },
      ema9: { period: 9, kind: 'ema' },
      ema21: { period: 21, kind: 'ema' },
    };
    for (const [name, series] of this.indicatorSeries) {
      const definition = definitions[name];
      if (!definition) {
        continue;
      }
      const ma = movingAverage(candles, definition.period, definition.kind);
      const maData = this.activeIndicators.has(name) ? ma : [];
      series.setData(
        this.chartInterval === 'day'
          ? maData
          : maData.map((p) => ({
              time: this.chartLwTimeMap.unixToLw.get(p.time) ?? p.time,
              value: p.value,
            })),
      );
    }
    if (this.bollingerSeries) {
      const bbOn = this.activeIndicators.has('bb20');
      if (bbOn && candles.length) {
        const bands = bollingerBands(candles, 20, 2);
        const upper = bands.map((b) => ({ time: b.time, value: b.upper }));
        const middle = bands.map((b) => ({ time: b.time, value: b.middle }));
        const lower = bands.map((b) => ({ time: b.time, value: b.lower }));
        if (this.chartInterval !== 'day') {
          const mapBand = (pts: { time: number; value: number }[]) =>
            pts.map((p) => ({
              time: this.chartLwTimeMap.unixToLw.get(p.time) ?? p.time,
              value: p.value,
            }));
          this.bollingerSeries.upper.setData(mapBand(upper));
          this.bollingerSeries.middle.setData(mapBand(middle));
          this.bollingerSeries.lower.setData(mapBand(lower));
        } else {
          this.bollingerSeries.upper.setData(upper);
          this.bollingerSeries.middle.setData(middle);
          this.bollingerSeries.lower.setData(lower);
        }
      } else {
        this.bollingerSeries.upper.setData([]);
        this.bollingerSeries.middle.setData([]);
        this.bollingerSeries.lower.setData([]);
      }
    }
    if (this.rsiSeries) {
      const rsi = relativeStrengthIndex(candles, 14);
      const rsiData = this.activeIndicators.has('rsi14') ? rsi : [];
      this.rsiSeries.setData(
        this.chartInterval === 'day'
          ? rsiData
          : rsiData.map((p) => ({
              time: this.chartLwTimeMap.unixToLw.get(p.time) ?? p.time,
              value: p.value,
            })),
      );
    }
  }

  private updateSessionMarkers(data: ChartResponse): void {
    if (!this.candleSeries) {
      return;
    }
    const bars = sessionStartBars(data.candles);
    const key = bars.map((bar) => bar.time).join(',');
    if (key === this.sessionMarkerKey) {
      return;
    }
    this.sessionMarkerKey = key;
    this.candleSeries.setMarkers(
      bars.map((bar) => ({
        time: this.chartLwTimeMap.unixToLw.get(bar.time) ?? bar.time,
        position: 'belowBar',
        color: '#787b86',
        shape: 'circle',
        text: `${istDate(bar.time)} · 09:15`,
        size: 0.7,
      })),
    );
  }

  private candleAtChartTime(time: number): ChartBar | undefined {
    const candles = this.lastChart?.candles;
    if (!candles?.length) {
      return undefined;
    }
    const unix = this.chartAxisUnix(time);
    const exact = candles.find((candle) => candle.time === unix);
    if (exact) {
      return exact;
    }
    if (this.chartInterval === 'day') {
      return undefined;
    }
    const stepMin = chartStepMinutes(this.chartInterval);
    const bucket = istSessionBucketStart(unix, stepMin);
    const bucketBar = candles.find((candle) => candle.time === bucket);
    if (bucketBar) {
      return bucketBar;
    }
    const halfStep = (stepMin * 60) / 2;
    return candles.find((candle) => Math.abs(candle.time - unix) <= halfStep);
  }

  private onCrosshairMove(param: TvCrosshairParam): void {
    // NOTE: this handler runs OUTSIDE Angular's zone (registered via runOutsideAngular).
    // Only re-enter the zone (triggering markForCheck) when the displayed candle changes.
    if (param.time == null || !this.lastChart) {
      if (this.crosshairCandle !== undefined) {
        this.crosshairCandle = undefined;
        this.ngZone.run(() => this.bumpView());
      }
      return;
    }
    const seriesValue = this.candleSeries ? param.seriesData?.get(this.candleSeries) : undefined;
    const fallback = this.candleAtChartTime(param.time);
    const value = seriesValue?.open != null ? seriesValue : fallback;
    if (!value || value.open == null || value.high == null || value.low == null || value.close == null) {
      if (this.crosshairCandle !== undefined) {
        this.crosshairCandle = undefined;
        this.ngZone.run(() => this.bumpView());
      }
      return;
    }
    const prevTime = this.crosshairCandle?.time;
    const newTime = istDateTime(fallback?.time ?? param.time, true);
    // Skip zone entry if still on the same bar — reduces CD to once per bar crossing.
    if (
      this.crosshairCandle !== undefined &&
      prevTime === newTime &&
      this.crosshairCandle.open === value.open &&
      this.crosshairCandle.close === value.close
    ) {
      return;
    }
    this.crosshairCandle = {
      time: newTime,
      open: value.open,
      high: value.high,
      low: value.low,
      close: value.close,
    };
    this.ngZone.run(() => this.bumpView());
  }

  private loadDrawings(): void {
    if (!this.pendingChartName) {
      this.drawings = [];
      return;
    }
    this.drawings = parseDrawings(
      localStorage.getItem(drawingStorageKey(this.drawingInstrumentKey(), this.chartInterval)),
    );
    this.selectedDrawingId = '';
  }

  private saveDrawings(): void {
    if (!this.pendingChartName) {
      return;
    }
    localStorage.setItem(
      drawingStorageKey(this.drawingInstrumentKey(), this.chartInterval),
      JSON.stringify(this.drawings),
    );
  }

  private drawingInstrumentKey(): string {
    if (this.marketKind === 'options' && this.optionsChartMode === 'underlying') {
      return `${this.optionUnderlying}-spot`;
    }
    return this.openedOption
      ? `${this.openedOption.underlying}-${this.openedOption.expiry}-${this.openedOption.strike}-${this.openedOption.side}`
      : this.pendingChartName;
  }

  private renderDrawings(): void {
    if (!this.tvChart || !this.candleSeries) {
      return;
    }
    for (const line of this.drawingPriceLines.values()) {
      this.candleSeries.removePriceLine(line);
    }
    for (const series of this.drawingTrendSeries.values()) {
      this.tvChart.removeSeries(series);
    }
    this.drawingPriceLines.clear();
    this.drawingTrendSeries.clear();

    for (const drawing of this.drawings) {
      if (drawing.kind === 'hline' && drawing.price != null) {
        this.drawingPriceLines.set(
          drawing.id,
          this.candleSeries.createPriceLine({
            price: drawing.price,
            color: drawing.color,
            lineWidth: this.selectedDrawingId === drawing.id ? 2 : 1,
            lineStyle: 0,
            axisLabelVisible: true,
            title: 'H',
          }),
        );
      }
      if (drawing.kind === 'trend' && drawing.from && drawing.to && this.lastChart?.candles.length) {
        const candles = normalizeChartCandles(this.lastChart.candles);
        const timeMin = candles[0].time;
        const timeMax = candles.at(-1)!.time;
        const series = this.tvChart.addLineSeries({
          color: drawing.color,
          lineWidth: this.selectedDrawingId === drawing.id ? 3 : 2,
          priceLineVisible: false,
          lastValueVisible: false,
          crosshairMarkerVisible: false,
        });
        series.setData(
          extendTrendSegment(drawing.from, drawing.to, timeMin, timeMax),
        );
        this.drawingTrendSeries.set(drawing.id, series);
      }
    }
  }

  private newDrawingId(): string {
    return `drawing-${Date.now()}-${Math.random().toString(16).slice(2)}`;
  }

  private bindChartResize(host: HTMLElement): void {
    // Run outside Angular zone so resize notifications don't trigger CD on every frame.
    // Resize only — never force default viewport (H-line status / toolbar layout used to reset zoom).
    this.ngZone.runOutsideAngular(() => {
      this.chartResize = new ResizeObserver(() => {
        this.syncChartHostSize(false);
      });
      this.chartResize.observe(host);
    });
  }

  private onChartClick(param: { point?: { x: number; y: number }; time?: number }): void {
    if (this.drawTool === 'none' || !this.candleSeries || !param.point) {
      return;
    }
    const price = this.candleSeries.coordinateToPrice(param.point.y);
    if (price == null) {
      return;
    }
    if (this.drawTool === 'hline') {
      this.drawings = [
        ...this.drawings,
        { id: this.newDrawingId(), kind: 'hline', color: '#f9a825', price },
      ];
      this.saveDrawings();
      this.renderDrawings();
      this.cancelDrawing();
      this.bumpView();
      return;
    }
    if (this.drawTool === 'trend' && param.time != null && this.tvChart) {
      if (!this.trendFrom) {
        this.trendFrom = { time: param.time, value: price };
        this.drawingStatus = 'First point set — click the second trend point';
        this.bumpView();
        return;
      }
      const a = this.trendFrom.time <= param.time ? this.trendFrom : { time: param.time, value: price };
      const b = this.trendFrom.time <= param.time ? { time: param.time, value: price } : this.trendFrom;
      this.drawings = [
        ...this.drawings,
        {
          id: this.newDrawingId(),
          kind: 'trend',
          color: '#f9a825',
          from: a,
          to: b,
        },
      ];
      this.saveDrawings();
      this.renderDrawings();
      this.cancelDrawing();
      this.bumpView();
    }
  }

  chartToolsHint(): string {
    const parts: string[] = [];
    if (this.activeIndicators.size) {
      parts.push(`${this.activeIndicators.size} indicator(s) on`);
    }
    if (this.drawings.length) {
      parts.push(`${this.drawings.length} drawing(s)`);
    }
    return parts.join(' · ');
  }
}
