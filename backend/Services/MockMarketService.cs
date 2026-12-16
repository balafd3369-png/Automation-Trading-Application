using System.Collections.Concurrent;
using System.Globalization;
using TradeWithBeast.Broker;
using TradeWithBeast.Formulas;
using TradeWithBeast.Models;
using TradeWithBeast.Services.MarketData;

namespace TradeWithBeast.Services;

public sealed class MockMarketService : IHostedService, IDisposable, ISystemHealthBoardProbeSource
{
    private static readonly TimeSpan ChartRequestBudget = TimeSpan.FromSeconds(35);

    private readonly ConcurrentDictionary<string, (ChartResponse Chart, DateTimeOffset SavedAt)> _chartResponseCache =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly object _gate = new();
    private readonly Random _rng = new(1270);
    private readonly List<LiveSymbol> _symbols = [];
    private readonly SeedStore _store;
    private readonly BrokerConnectionManager _brokers;
    private readonly EquitySymbolCatalog _catalog;
    private readonly ILogger<MockMarketService> _log;
    private readonly ChartLiveStreamService _chartLiveStream;
    private readonly MStockMarketDataWebSocketHealth? _wsHealth;
    private readonly DhanMarketDataWebSocketHealth? _dhanWsHealth;
    private readonly DhanReferenceFeed? _dhan;
    private readonly ZoneOhlcArchiveStore _zoneArchive;
    private readonly WorkerHeartbeatRegistry _workerHeartbeats;
    private readonly NseEquityInstrumentTokenResolver? _equityTokenResolver;
    private int _fullBoardPrimeRunning;
    private readonly Dictionary<string, List<IntradayTickBuilder.Tick>> _intradayTicks = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<IntradayTickBuilder.Tick>> _optionIntradayTicks =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ChartBar> _optionDhanFormingTail =
        new(StringComparer.OrdinalIgnoreCase);
    private Timer? _timer;                                   // kept for StopAsync/Dispose compat
    private CancellationTokenSource? _tickCts;               // drives the new PeriodicTimer loop
    private CancellationTokenSource? _historyCts;
    private DateTimeOffset _updatedAt = DateTimeOffset.UtcNow;
    private string _feed = "awaiting broker login";
    private int _busy;                                        // kept — used by legacy callers if any

    // Last published LTP per symbol: skip SignalR chart-live push when price hasn't moved.
    private readonly ConcurrentDictionary<string, decimal> _lastPublishedLtp
        = new(StringComparer.OrdinalIgnoreCase);
    private int _missingQuoteCursor;
    private int _chartWarmupScheduled;
    private int _zoneHistoryRefreshInProgress;   // guard: prevent concurrent RefreshIndexZoneHistoryIfNeededAsync runs
    private int _refreshLiveInProgress;          // guard: prevent concurrent RefreshLiveAsync background runs
    private bool _demoZoneSeedsApplied;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _quoteRejectLogThrottle = new(StringComparer.OrdinalIgnoreCase);
    // REST LTP/OHLC snapshots can lag or differ from the websocket feed; while ticks are streaming, they must not overwrite Last.
    private readonly ConcurrentDictionary<string, DateTimeOffset> _streamTickAt = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan StreamTickOwnsLastFor = TimeSpan.FromSeconds(5);
    private readonly StreamDriftGuard _streamDrift = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _streamDriftLogAt = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _liveLastAcceptedAt = new(StringComparer.OrdinalIgnoreCase);
    // Broker daily history carries no bar for the running session, and BrokerQuoteGate rejects every broker
    // price outside market hours; stored minute candles are the only source for today's open and the
    // after-hours price of symbols that never received a live tick since startup.
    private readonly ICandleStore? _candleStore;
    private IReadOnlyDictionary<string, StoredSessionSnapshot> _storedSession =
        new Dictionary<string, StoredSessionSnapshot>(StringComparer.OrdinalIgnoreCase);
    private DateOnly _storedSessionDate;
    private readonly Dictionary<string, DateOnly> _zoneOpenCorrectedOn = new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan StoredSessionRefreshEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan OffSessionQuoteRefreshEvery = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan McxOnlyQuoteRefreshEvery = TimeSpan.FromSeconds(10);
    private DateTimeOffset _lastOffSessionQuoteRefreshUtc;
    private readonly ConcurrentDictionary<string, (DateTimeOffset SavedAt, IReadOnlyList<OptionChainItem> Chain)> _optionChainCache =
        new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, Lazy<Task<IReadOnlyList<OptionChainItem>>>> _optionChainInflight =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly TimeSpan OptionChainLiveFreshFor = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan OptionChainClosedFreshFor = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan OptionChainLiveServeStaleFor = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan OptionChainClosedServeStaleFor = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan OptionChainWarmerLiveFreshFor = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan OptionChainWarmerRateLimitPause = TimeSpan.FromSeconds(5);
    private const decimal OptionChainSpotRadiusPoints = 500m;

    private IBrokerMarketClient Broker => _brokers.Market;

    /// <summary>True while the board random-walks demo prices because no broker or Dhan feed is connected.</summary>
    public bool UsingDemoPrices => !(_dhan?.PreferDhanForDisplay == true && _dhan.IsActive) && !Broker.HasSession;

    private bool IsDhanPrimary => _brokers.UsesDhan && _dhan is { IsActive: true, PreferDhanForDisplay: true };

    private bool UseDhanChartData => _dhan is { IsActive: true, PreferDhanForDisplay: true };

    private bool MarketDataReady => Broker.HasSession || IsDhanPrimary;

    private string DhanFeedLabel() =>
        IsDhanPrimary ? "Dhan (prices · charts · orders)" : "Dhan (prices/charts)";

    /// <summary>When true, board LTP should follow m.Stock worker ticks instead of Dhan REST cache.</summary>
    private bool ShouldFailOverBoardLtpToMStock(string? boardName = null)
    {
        if (_dhan is not { IsActive: true, PreferDhanForDisplay: true })
        {
            return false;
        }

        if (_dhanWsHealth?.IsHealthy(TimeSpan.FromSeconds(15)) == true)
        {
            return false;
        }

        if (_dhan.IsChartsRateLimited() || !_dhan.IsLtpFeedHealthy)
        {
            return true;
        }

        if (!string.IsNullOrWhiteSpace(boardName) && _dhan.IsCachedBoardQuoteStale(boardName))
        {
            return true;
        }

        return true;
    }

    private bool UseDhanLtpForBoardSymbol(string boardName) =>
        _dhan?.PreferDhanLtpFor(boardName) == true && !ShouldFailOverBoardLtpToMStock(boardName);

    private bool CanLoadZoneHistory(LiveSymbol symbol) =>
        symbol.InstrumentToken > 0
        || IndexUniverse.IsIndex(symbol.Name)
        || _dhan?.CanLoadCharts(symbol.Name) == true;

    private string ZoneHistorySource(LiveSymbol symbol) =>
        _dhan?.CanLoadCharts(symbol.Name) == true && (_dhan.PreferDhanForDisplay || IsDhanPrimary)
            ? ZoneOhlcConsistency.SourceDhan
            : ZoneOhlcConsistency.SourceBroker;

    public MockMarketService(
        IWebHostEnvironment env,
        BrokerConnectionManager brokers,
        EquitySymbolCatalog catalog,
        ChartLiveStreamService chartLiveStream,
        MStockMarketDataWebSocketHealth wsHealth,
        DhanMarketDataWebSocketHealth dhanWsHealth,
        DhanReferenceFeed dhan,
        ZoneOhlcArchiveStore zoneArchive,
        WorkerHeartbeatRegistry workerHeartbeats,
        ILogger<MockMarketService> log,
        NseEquityInstrumentTokenResolver? equityTokenResolver = null,
        ICandleStore? candleStore = null)
    {
        _candleStore = candleStore;
        _store = new SeedStore(Path.Combine(env.ContentRootPath, "data", "mock-board.json"));
        _brokers = brokers;
        _catalog = catalog;
        _chartLiveStream = chartLiveStream;
        _wsHealth = wsHealth;
        _dhanWsHealth = dhanWsHealth;
        _dhan = dhan;
        _zoneArchive = zoneArchive;
        _workerHeartbeats = workerHeartbeats;
        _log = log;
        _equityTokenResolver = equityTokenResolver;
    }

    public void Dispose()
    {
        _tickCts?.Cancel();
        _tickCts?.Dispose();
        _tickCts = null;
        _timer?.Dispose();
        _timer = null;
        var cts = _historyCts;
        _historyCts = null;
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        cts.Dispose();
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            _symbols.Clear();
            foreach (var seed in _store.LoadOrSeed())
            {
                var live = new LiveSymbol
                {
                    Name = seed.Name,
                    HighTwoDaysAgo = seed.HighTwoDaysAgo,
                    LowTwoDaysAgo = seed.LowTwoDaysAgo,
                    YesterdayHigh = seed.YesterdayHigh,
                    YesterdayLow = seed.YesterdayLow,
                    TodayOpen = seed.TodayOpen,
                    Last = seed.LastSeed,
                    PreviousClose = seed.LastSeed,
                    Exchange = IndexUniverse.DefaultExchange(seed.Name),
                };
                if (IndexUniverse.IsIndex(live.Name))
                {
                    live.Exchange = IndexUniverse.DefaultExchange(live.Name);
                    live.InstrumentToken = IndexUniverse.DefaultInstrumentToken(live.Name);
                }

                _symbols.Add(live);
            }

            IndexUniverse.RegisterPhase1bPilotInstrumentTokens();
            foreach (var live in _symbols)
            {
                if (IndexUniverse.IsIndex(live.Name))
                {
                    continue;
                }

                if (live.InstrumentToken <= 0
                    && IndexUniverse.TryGetEquityInstrumentToken(live.Name, out var token))
                {
                    live.InstrumentToken = token;
                    live.Exchange ??= "NSE";
                }
            }

            _updatedAt = DateTimeOffset.UtcNow;
        }

        _workerHeartbeats.Pulse(MonitoredWorkerNames.MockMarketService, WorkerRunStatus.Starting);

        // Purge zone archive entries whose latest session is older than "yesterday".
        // This prevents stale data (e.g. SENSEX missing a session due to a Dhan API gap)
        // from producing wrong B1/B2/S1/S2 zone levels after a large overnight move.
        _zoneArchive.PurgeStaleEntries(NseCashSession.IstToday());

        // Zone priming below reads TodayOpen, so the stored session must be in place before it starts.
        try
        {
            RefreshStoredSessionAsync(cancellationToken).Wait(TimeSpan.FromSeconds(8), cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Stored session snapshot load failed at startup.");
        }

        // PeriodicTimer loop — strictly sequential (each tick completes before next starts),
        // no fire-and-forget allocations, missed ticks are dropped rather than stacked.
        _tickCts = new CancellationTokenSource();
        _ = RunTickLoopAsync(_tickCts.Token);
        _historyCts = new CancellationTokenSource();
        _ = Task.Run(() => LoadHistoryLoopAsync(_historyCts.Token));
        _ = Task.Run(() => WarmIndexOptionChainsLoopAsync(_historyCts.Token));
        _ = Task.Run(() => StoredSessionLoopAsync(_historyCts.Token));
        _ = Task.Run(() => PrimePhase1b1ZoneTargetsAsync(_historyCts.Token));
        if (_dhan?.IsActive != true)
        {
            _ = Task.Run(() => PrimeIndexZonesFromDhanAsync(_historyCts.Token));
            _ = Task.Run(() => DeferredEquityZonePrimeAsync(_historyCts.Token));
        }
        _workerHeartbeats.Pulse(
            MonitoredWorkerNames.MockMarketService,
            WorkerRunStatus.Running,
            markSuccessfulExecution: true);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _tickCts?.Cancel();              // stop the PeriodicTimer loop
        _timer?.Change(Timeout.Infinite, 0); // stop legacy timer if still alive
        _workerHeartbeats.Pulse(MonitoredWorkerNames.MockMarketService, WorkerRunStatus.Stopped);
        return Task.CompletedTask;
    }

    /// <summary>Recompute B1/B2/S1/S2 from the active broker's daily OHLC (not demo seed).</summary>
    public void NotifyBrokerSessionEstablished()
    {
        if (_dhan?.PreferDhanForDisplay == true && _dhan.IsActive)
        {
            _ = Task.Run(() => PrimeFullBoardQuoteAndZonesAsync(CancellationToken.None));
            return;
        }

        lock (_gate)
        {
            foreach (var symbol in _symbols)
            {
                symbol.HistoryLoaded = false;
                symbol.ZonesVerified = false;
                symbol.ZoneFailReason = "awaiting-broker-history";
                symbol.YesterdayHigh = 0;
                symbol.YesterdayLow = 0;
                symbol.HighTwoDaysAgo = 0;
                symbol.LowTwoDaysAgo = 0;
            }

            _intradayTicks.Clear();
        }

        _ = Task.Run(() => PrimePhase1b1ZoneTargetsAsync(CancellationToken.None));
        _ = Task.Run(() => PrimeBrokerZoneHistoryAsync(CancellationToken.None));
        _ = Task.Run(() => PrimeIndexZonesFromDhanAsync(CancellationToken.None));
        _ = Task.Run(() => DeferredEquityZonePrimeAsync(CancellationToken.None));
        _ = Task.Run(() => PrimeAllBoardQuotesAsync(CancellationToken.None));
    }

    private static readonly string[] Phase1b1ZonePriority =
        IndexUniverse.IndexNames
            .Concat(IndexUniverse.Phase1bPilotSymbols)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    /// <summary>Phase 1B.1 — priority Sabo verify for indices + pilot equities.</summary>
    public async Task PrimePhase1b1ZoneTargetsAsync(CancellationToken ct)
    {
        if (!MarketDataReady)
        {
            return;
        }

        IndexUniverse.RegisterPhase1bPilotInstrumentTokens();
        await Task.Delay(300, ct);

        foreach (var name in Phase1b1ZonePriority)
        {
            ct.ThrowIfCancellationRequested();
            LiveSymbol? symbol;
            lock (_gate)
            {
                symbol = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (symbol is null)
                {
                    continue;
                }

                if (symbol.InstrumentToken <= 0)
                {
                    symbol.InstrumentToken = IndexUniverse.DefaultInstrumentToken(name);
                }

                if (string.IsNullOrWhiteSpace(symbol.Exchange))
                {
                    symbol.Exchange = IndexUniverse.DefaultExchange(name);
                }

                PrepareSymbolForZonePrime(symbol);
            }

            try
            {
                var candles = await LoadZoneDayCandlesAsync(symbol, ct);
                if (candles.Count >= 2)
                {
                    ApplyHistory(symbol, candles, ZoneHistorySource(symbol));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Phase 1B.1 zone prime failed for {Name}", name);
            }

            await Task.Delay(250, ct);
        }
    }

    /// <summary>NIFTY/SENSEX/BANKNIFTY/FINNIFTY — daily OHLC from Dhan (rescales wrong broker chunks).</summary>
    private async Task PrimeIndexZonesFromDhanAsync(CancellationToken ct)
    {
        await Task.Delay(1500, ct);
        if (_dhan?.IsActive != true)
        {
            return;
        }

        foreach (var indexName in IndexUniverse.IndexNames)
        {
            ct.ThrowIfCancellationRequested();
            LiveSymbol? symbol;
            lock (_gate)
            {
                symbol = _symbols.FirstOrDefault(s =>
                    s.Name.Equals(indexName, StringComparison.OrdinalIgnoreCase));
            }

            if (symbol is null)
            {
                continue;
            }

            if (symbol.ZonesVerified && symbol.VerifiedTradeDate == TodayIst())
            {
                continue;
            }

            try
            {
                var candles = await TryDhanZoneDayCandlesAsync(symbol, ct);
                if (candles.Count >= 2)
                {
                    ApplyHistory(symbol, candles, ZoneOhlcConsistency.SourceDhan);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Dhan index zone prime failed for {Name}", indexName);
            }

            await Task.Delay(350, ct);
        }
    }

    private async Task PrimeEquityZonesFromDhanAsync(CancellationToken ct)
    {
        await Task.Delay(2500, ct);
        if (_dhan?.IsActive != true || (!_dhan.UseForEquityCharts && !IsDhanPrimary))
        {
            return;
        }

        List<LiveSymbol> equities;
        lock (_gate)
        {
            equities = _symbols
                .Where(s => !IndexUniverse.IsIndex(s.Name))
                .OrderBy(s => s.ZonesVerified ? 1 : 0)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        foreach (var symbol in equities)
        {
            ct.ThrowIfCancellationRequested();
            if (symbol.ZonesVerified && symbol.VerifiedTradeDate == TodayIst())
            {
                continue;
            }

            try
            {
                var candles = await TryDhanZoneDayCandlesAsync(symbol, ct);
                if (candles.Count >= 2)
                {
                    lock (_gate)
                    {
                        ApplyHistory(symbol, candles, ZoneOhlcConsistency.SourceDhan);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Dhan equity zone prime failed for {Name}", symbol.Name);
            }

            await Task.Delay(320, ct);
        }
    }

    public IReadOnlyList<string> GetBoardEquitySymbolsForDhanPoll()
    {
        lock (_gate)
        {
            return _symbols
                .Where(s => !IndexUniverse.IsIndex(s.Name))
                .Select(s => s.Name)
                .ToList();
        }
    }

    public IReadOnlyList<DhanFeedInstrument> GetDhanWebSocketInstruments() =>
        _dhan?.BuildWebSocketInstrumentList(GetBoardEquitySymbolsForDhanPoll()) ?? [];

    public async Task IngestDhanWebSocketTicksAsync(IReadOnlyList<DhanWebSocketTick> ticks, CancellationToken ct = default)
    {
        if (_dhan is null || !_dhan.IsActive || ticks.Count == 0)
        {
            return;
        }

        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        var pushNames = new List<string>();
        lock (_gate)
        {
            foreach (var tick in ticks)
            {
                if (!_dhan.TryResolveBoardNameFromSecurityId(tick.SecurityId, out var boardName))
                {
                    continue;
                }

                var symbol = _symbols.FirstOrDefault(s => s.Name.Equals(boardName, StringComparison.OrdinalIgnoreCase));
                if (symbol is null)
                {
                    continue;
                }

                if (!UseDhanLtpForBoardSymbol(symbol.Name))
                {
                    continue;
                }

                var decision = BrokerQuoteGate.EvaluateLastPrice(
                    symbol.Name,
                    tick.Last,
                    symbol.Last,
                    symbol.TodayOpen,
                    symbol.PreviousClose);
                if (!decision.Accept)
                {
                    LogQuoteReject(symbol.Name, tick.Last, decision);
                    continue;
                }

                symbol.Last = tick.Last;
                symbol.DataTimestamp = tick.ExchangeTimestamp ?? DateTimeOffset.UtcNow;
                if (tick.DayOpen > 0 && BrokerQuoteGate.ShouldApplyTodayOpen(
                        symbol.Name,
                        tick.DayOpen,
                        symbol.Last,
                        symbol.TodayOpen,
                        symbol.PreviousClose))
                {
                    symbol.TodayOpen = tick.DayOpen;
                }

                RepairCorruptIndexTodayOpen(symbol);
                RecordIntradayTick(symbol.Name, tick.Last, symbol.TodayOpen);
                if (_chartLiveStream.HasWatchers(symbol.Name))
                {
                    pushNames.Add(symbol.Name);
                }
            }

            if (ticks.Count > 0)
            {
                _feed = "Dhan websocket";
                _updatedAt = DateTimeOffset.UtcNow;
                _dhan?.NoteWebSocketQuoteActivity();
            }
        }

        foreach (var name in pushNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await PublishChartLiveAsync(name);
        }
    }

    /// <summary>One-shot startup: full-board Dhan OHLC → zones (no m.Stock).</summary>
    public async Task BootstrapDhanMarketAsync(CancellationToken ct)
    {
        if (_dhan is null || !_dhan.IsActive)
        {
            return;
        }

        await PrimeFullBoardQuoteAndZonesAsync(ct);
    }

    /// <summary>Phase 1C — quote → token → zone for all board equities (Dhan and/or m.Stock).</summary>
    public async Task PrimeFullBoardQuoteAndZonesAsync(CancellationToken ct)
    {
        if (Interlocked.Exchange(ref _fullBoardPrimeRunning, 1) == 1)
        {
            return;
        }

        try
        {
            RegisterEquityInstrumentTokensFromDhan();
            await PrimeBoardEquityQuotesAsync(ct);
            await ResolveMissingEquityTokensAsync(ct);
            await PrimeIndexZonesFromDhanAsync(ct);
            await PrimeEquityZonesFromDhanAsync(ct);
            await RunZoneConsistencyPassAsync(fullPass: true, ct);
            _log.LogInformation("Phase 1C full-board quote + zone prime finished.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Phase 1C full-board prime failed.");
        }
        finally
        {
            Interlocked.Exchange(ref _fullBoardPrimeRunning, 0);
        }
    }

    private void RegisterEquityInstrumentTokensFromDhan()
    {
        if (_dhan is null || !_dhan.IsActive)
        {
            return;
        }

        IndexUniverse.RegisterPhase1bPilotInstrumentTokens();
        var registered = 0;
        lock (_gate)
        {
            foreach (var name in IndexUniverse.Equities)
            {
                if (IndexUniverse.TryGetEquityInstrumentToken(name, out _))
                {
                    continue;
                }

                if (!_dhan.TryGetEquitySecurityIdForBoard(name, out var securityId) || securityId <= 0)
                {
                    continue;
                }

                IndexUniverse.RegisterEquityInstrumentToken(name, securityId);
                var live = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (live is not null)
                {
                    live.InstrumentToken = securityId;
                    live.Exchange ??= "NSE";
                }

                registered++;
            }
        }

        if (registered > 0)
        {
            _log.LogInformation("Registered {Count} equity tokens from Dhan scrip.", registered);
        }
    }

    private async Task ResolveMissingEquityTokensAsync(CancellationToken ct)
    {
        if (_equityTokenResolver is null || !Broker.HasSession)
        {
            return;
        }

        List<string> missing;
        lock (_gate)
        {
            missing = _symbols
                .Where(s => !IndexUniverse.IsIndex(s.Name))
                .Where(s => !IndexUniverse.TryGetEquityInstrumentToken(s.Name, out _))
                .Select(s => s.Name)
                .ToList();
        }

        if (missing.Count == 0)
        {
            return;
        }

        var resolved = await _equityTokenResolver.ResolveBoardEquitiesAsync(missing, ct);
        if (resolved > 0)
        {
            lock (_gate)
            {
                foreach (var symbol in _symbols)
                {
                    if (IndexUniverse.TryGetEquityInstrumentToken(symbol.Name, out var token) && token > 0)
                    {
                        symbol.InstrumentToken = token;
                    }
                }
            }
        }
    }

    /// <summary>Populate LTP for all board equities (Dhan OHLC poll and broker LTP backfill).</summary>
    public async Task PrimeBoardEquityQuotesAsync(CancellationToken ct)
    {
        if (_dhan is { IsActive: true })
        {
            var equities = GetBoardEquitySymbolsForDhanPoll();
            try
            {
                await _dhan.RefreshMarketQuotesAsync(equities, [], ct);
                await ApplyDhanReferenceQuotesAsync(_dhan.CachedQuotesSnapshot(), ct, applyAllBoardMatches: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Dhan full-board quote refresh failed.");
            }
        }

        if (Broker.HasSession)
        {
            await PrimeUnpricedBoardQuotesViaBrokerAsync(ct);
        }

        lock (_gate)
        {
            if (_dhan?.IsActive == true)
            {
                _feed = DhanFeedLabel();
            }

            _updatedAt = DateTimeOffset.UtcNow;
        }
    }

    private async Task PrimeUnpricedBoardQuotesViaBrokerAsync(CancellationToken ct)
    {
        List<string> names;
        lock (_gate)
        {
            names = _symbols
                .Where(s => !IndexUniverse.IsIndex(s.Name))
                .Where(LooksLikeUnpricedSeed)
                .Select(s => s.Name)
                .ToList();
        }

        if (names.Count == 0)
        {
            return;
        }

        foreach (var chunk in names.Chunk(36))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var ltp = await Broker.GetLtpForBoardNamesAsync(chunk.ToList(), ct);
                lock (_gate)
                {
                    foreach (var symbol in _symbols)
                    {
                        if (!ltp.TryGetValue(symbol.Name, out var last) || last <= 0)
                        {
                            continue;
                        }

                        ApplyBrokerLast(symbol, last);
                    }

                    _updatedAt = DateTimeOffset.UtcNow;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Broker LTP backfill failed for {Count} symbols.", chunk.Length);
            }

            await Task.Delay(200, ct);
        }

        using var budget = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await RefreshUnpricedSeedQuotesAsync(budget.Token);
    }

    /// <summary>Equity zone history hits Dhan chart API per symbol — defer so index/stock charts load first.</summary>
    private async Task DeferredEquityZonePrimeAsync(CancellationToken ct)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(4), ct);
            await PrimeEquityZonesFromDhanAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    public IReadOnlyList<int> GetWebSocketInstrumentTokens()
    {
        if (_dhan?.PreferDhanForDisplay == true && _dhan.IsActive)
        {
            return [];
        }

        var set = new HashSet<int>();
        foreach (var token in IndexUniverse.AllKnownIndexInstrumentTokens())
        {
            set.Add(token);
        }

        foreach (var token in GetWatchedOptionInstrumentTokens())
        {
            set.Add(token);
        }

        lock (_gate)
        {
            foreach (var symbol in _symbols)
            {
                if (symbol.InstrumentToken > 0)
                {
                    set.Add(symbol.InstrumentToken);
                }
            }
        }

        return set.OrderBy(t => t).ToList();
    }

    public async Task PublishWatchedOptionChartsLiveAsync(CancellationToken ct = default)
    {
        var dhanOptions = _dhan?.PreferDhanForDisplay == true && _dhan.IsActive;
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        if (!dhanOptions && !Broker.HasSession)
        {
            return;
        }

        foreach (var (chartName, interval) in ChartLiveStreamService.WatchedCharts())
        {
            if (!OptionChartLabelParser.LooksLikeOptionChartName(chartName))
            {
                continue;
            }

            if (!OptionChartLabelParser.TryParse(chartName, out var spec))
            {
                continue;
            }

            OptionQuoteSnap? quote = null;
            if (dhanOptions
                && _dhan!.TryResolveOptionTradingSymbol(
                    spec.Underlying,
                    spec.Expiry,
                    spec.Strike,
                    spec.Side,
                    out var fno,
                    out var cacheKey)
                && _dhan.TryGetCachedQuote(cacheKey, out var cached)
                && cached.Last > 0)
            {
                quote = new OptionQuoteSnap(
                    fno.TradingSymbol,
                    fno.SecurityId,
                    cached.Last,
                    cached.Open,
                    cached.Close,
                    fno.ExchangeSegment,
                    Timestamp: cached.Timestamp ?? DateTimeOffset.UtcNow);
            }
            else if (Broker.HasSession)
            {
                try
                {
                    quote = await Broker.GetOptionQuoteAsync(spec.Underlying, spec.Expiry, spec.Strike, spec.Side, ct);
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.LogDebug(ex, "Option live quote failed for {Chart}", chartName);
                    continue;
                }
            }

            if (quote is null)
            {
                continue;
            }

            if (quote is null || quote.Last <= 0)
            {
                continue;
            }

            var todayOpen = quote.Open > 0 ? quote.Open : quote.Last;
            SymbolSnapshot underlyingSnap;
            lock (_gate)
            {
                var underlying = _symbols.FirstOrDefault(s =>
                    s.Name.Equals(spec.Underlying, StringComparison.OrdinalIgnoreCase));
                underlyingSnap = underlying is null
                    ? new SymbolSnapshot(spec.Underlying, quote.Last, todayOpen, 0, 0, 0, 0, 0, 0, 0, 0, 0, "RANGE BOUND", false, 0)
                    : ToSnapshot(underlying);
            }

            if (dhanOptions)
            {
                var tailKey = $"{chartName}|{interval}";
                ChartBar? tail;
                lock (_gate)
                {
                    _optionDhanFormingTail.TryGetValue(tailKey, out tail);
                }

                if (tail is null)
                {
                    continue;
                }

                if (!NseCashSession.IsLiveIntradayWindowNow())
                {
                    continue;
                }

                var patched = ChartDhanParity.PatchFormingBarFromLtp(tail, quote.Last, _log);
                if (!IntradayBarGuard.TryValidateLiveBar(patched, _log, "PublishWatchedOptionChartsLiveAsync", chartName))
                {
                    continue;
                }

                lock (_gate)
                {
                    _optionDhanFormingTail[tailKey] = patched;
                }

                await _chartLiveStream.PublishAsync(
                    new ChartLiveUpdate(
                        chartName,
                        interval,
                        patched,
                        quote.Last,
                        underlyingSnap.B2,
                        underlyingSnap.B1,
                        underlyingSnap.S,
                        underlyingSnap.S1,
                        underlyingSnap.S2,
                        DateTimeOffset.UtcNow,
                        ChartSource.Dhan,
                        FormingPatchOnly: true),
                    ct);
            }
            else
            {
                RecordOptionIntradayTick(chartName, quote.Last, todayOpen);

                List<IntradayTickBuilder.Tick> ticks;
                lock (_gate)
                {
                    _optionIntradayTicks.TryGetValue(chartName, out ticks!);
                    ticks ??= [];
                }

                if (ticks.Count == 0)
                {
                    continue;
                }

                if (!NseCashSession.IsLiveIntradayWindowNow())
                {
                    continue;
                }

                var bars = IntradayTickBuilder.BuildBars(ticks, interval, todayOpen);
                if (bars.Count == 0)
                {
                    continue;
                }

                var bar = bars[^1];
                if (!IntradayBarGuard.TryValidateLiveBar(bar, _log, "PublishWatchedOptionChartsLiveAsync/ticks", chartName))
                {
                    continue;
                }

                await _chartLiveStream.PublishAsync(
                    new ChartLiveUpdate(
                        chartName,
                        interval,
                        bar,
                        quote.Last,
                        underlyingSnap.B2,
                        underlyingSnap.B1,
                        underlyingSnap.S,
                        underlyingSnap.S1,
                        underlyingSnap.S2,
                        DateTimeOffset.UtcNow),
                    ct);
            }

            if (quote.InstrumentToken > 0)
            {
                lock (_gate)
                {
                    _optionInstrumentTokens[chartName] = quote.InstrumentToken;
                }
            }
        }
    }

    /// <summary>~1s live push for watched index/equity charts (TradingView-style forming candle).</summary>
    public async Task PublishWatchedSpotChartsLiveAsync(CancellationToken ct = default)
    {
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        var watchNames = ChartLiveStreamService.WatchedCharts()
            .Where(w => !OptionChartLabelParser.LooksLikeOptionChartName(w.Name))
            .Select(w => w.Name.Trim().ToUpperInvariant())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var normalized in watchNames)
        {
            if (_dhan?.PreferDhanLtpFor(normalized) == true
                && _dhan.TryGetCachedQuote(normalized, out var dhanQuote))
            {
                lock (_gate)
                {
                    var symbol = _symbols.FirstOrDefault(s =>
                        s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
                    if (symbol is not null)
                    {
                        ApplyDhanReferenceQuote(symbol, dhanQuote);
                    }
                }

                await PublishChartLiveAsync(normalized);
                continue;
            }

            if (Broker.HasSession)
            {
                try
                {
                    var quote = await Broker.GetBoardQuoteAsync(normalized, ct);
                    if (quote is not null && quote.Last > 0)
                    {
                        lock (_gate)
                        {
                            var symbol = _symbols.FirstOrDefault(s =>
                                s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
                            if (symbol is not null)
                            {
                                ApplyBrokerQuote(symbol, quote);
                                RecordIntradayTick(symbol.Name, symbol.Last, symbol.TodayOpen);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    _log.LogDebug(ex, "Spot chart live quote failed for {Name}", normalized);
                }
            }

            await PublishChartLiveAsync(normalized);
        }
    }

    private readonly Dictionary<string, int> _optionInstrumentTokens = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<int> GetWatchedOptionInstrumentTokens()
    {
        lock (_gate)
        {
            return _optionInstrumentTokens.Values.Where(t => t > 0).Distinct().ToList();
        }
    }

    private void RecordOptionIntradayTick(string chartName, decimal last, decimal todayOpen)
    {
        if (last <= 0 || !ChartSessionMerger.IsCashSessionOpen(ChartSessionMerger.IstNow()))
        {
            return;
        }

        lock (_gate)
        {
            if (!_optionIntradayTicks.TryGetValue(chartName, out var ticks))
            {
                ticks = [];
                _optionIntradayTicks[chartName] = ticks;
            }

            if (!UseDhanChartData && ticks.Count == 0 && todayOpen > 0)
            {
                IntradayTickBuilder.BootstrapFromOpen(ticks, todayOpen, last);
            }

            IntradayTickBuilder.Record(ticks, last);
        }
    }

    public bool TryApplyWorkerBoardTick(string boardName, decimal last, DateTimeOffset? exchangeTimestamp = null)
    {
        if (last <= 0 || string.IsNullOrWhiteSpace(boardName))
        {
            return false;
        }

        if (!ShouldFailOverBoardLtpToMStock(boardName))
        {
            return false;
        }

        lock (_gate)
        {
            var symbol = _symbols.FirstOrDefault(s => s.Name.Equals(boardName, StringComparison.OrdinalIgnoreCase));
            if (symbol is null)
            {
                return false;
            }

            symbol.Last = last;
            symbol.DataTimestamp = exchangeTimestamp ?? DateTimeOffset.UtcNow;
            _streamTickAt[symbol.Name] = DateTimeOffset.UtcNow;
            _liveLastAcceptedAt[symbol.Name] = DateTimeOffset.UtcNow;
            RepairCorruptIndexTodayOpen(symbol);
            RecordIntradayTick(symbol.Name, last, symbol.TodayOpen);
            _feed = $"{_brokers.ActiveDisplayName} websocket (dhan failover)";
            _updatedAt = DateTimeOffset.UtcNow;
        }

        return true;
    }

    public async Task IngestWebSocketTicksAsync(IReadOnlyList<MStockWebSocketTick> ticks, CancellationToken ct = default)
    {
        if (_dhan?.PreferDhanForDisplay == true && _dhan.IsActive && !ShouldFailOverBoardLtpToMStock())
        {
            return;
        }

        if (ticks.Count == 0 || !Broker.HasSession)
        {
            return;
        }

        // Allow ticks when at least one trading session is active
        var nseOpen = NseCashSession.IsLiveIntradayWindowNow();
        var mcxOpen = McxTradingSession.IsLiveIntradayWindowNow();
        if (!nseOpen && !mcxOpen)
        {
            return;
        }

        var pushNames = new List<string>();
        lock (_gate)
        {
            foreach (var tick in ticks)
            {
                var symbol = ResolveSymbolForWebSocketTick(tick);
                if (symbol is null)
                {
                    continue;
                }

                // Per-symbol session gate: MCX ticks allowed only during MCX window; NSE ticks during NSE window
                var isSymbolMcx = CommodityUniverse.IsCommodity(symbol.Name);
                if (isSymbolMcx && !mcxOpen)
                {
                    continue;
                }

                if (!isSymbolMcx && !nseOpen)
                {
                    continue;
                }

                if (UseDhanLtpForBoardSymbol(symbol.Name))
                {
                    continue;
                }

                if (_streamDrift.ShouldDropStreamTick(symbol.Name, tick.Last, symbol.Last, DateTimeOffset.UtcNow))
                {
                    continue;
                }

                var failOver = ShouldFailOverBoardLtpToMStock(symbol.Name);
                var decision = failOver
                    ? new BrokerQuoteGate.LastPriceDecision(true, BrokerQuoteGate.RejectReason.None, tick.Last)
                    : BrokerQuoteGate.EvaluateLastPrice(
                        symbol.Name,
                        tick.Last,
                        symbol.Last,
                        symbol.TodayOpen,
                        symbol.PreviousClose);
                if (!decision.Accept)
                {
                    LogQuoteReject(symbol.Name, tick.Last, decision);
                    continue;
                }

                symbol.Last = tick.Last;
                symbol.DataTimestamp = tick.ExchangeTimestamp ?? DateTimeOffset.UtcNow;
                _streamTickAt[symbol.Name] = DateTimeOffset.UtcNow;
                _liveLastAcceptedAt[symbol.Name] = DateTimeOffset.UtcNow;
                if (tick.InstrumentToken > 0)
                {
                    symbol.InstrumentToken = tick.InstrumentToken;
                }

                if (BrokerQuoteGate.ShouldApplyTodayOpen(symbol.Name, tick.Open, symbol.Last, symbol.TodayOpen, symbol.PreviousClose))
                {
                    symbol.TodayOpen = tick.Open;
                }

                RepairCorruptIndexTodayOpen(symbol);
                RecordIntradayTick(symbol.Name, tick.Last, symbol.TodayOpen);
                if (_chartLiveStream.HasWatchers(symbol.Name))
                {
                    pushNames.Add(symbol.Name);
                }
            }

            _feed = ShouldFailOverBoardLtpToMStock()
                ? $"{_brokers.ActiveDisplayName} websocket (dhan failover)"
                : $"{_brokers.ActiveDisplayName} websocket";
            _updatedAt = DateTimeOffset.UtcNow;
        }

        foreach (var name in pushNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await PublishChartLiveAsync(name);
        }
    }

    public BoardResponse Snapshot()
    {
        lock (_gate)
        {
            var rows = _symbols.Select(ToSnapshot).ToList();
            return new BoardResponse(
                new BoardCounts(
                    rows.Count(r => r.QuoteVerified && r.Mark == NiftyZoneFormula.Buying),
                    rows.Count(r => r.QuoteVerified && r.Mark == NiftyZoneFormula.Selling),
                    rows.Count(r => r.QuoteVerified && r.Mark == NiftyZoneFormula.RangeBound)),
                rows,
                _updatedAt,
                _feed);
        }
    }

    public ChartResponse? Chart(string name) => ChartAsync(name, "day", CancellationToken.None).GetAwaiter().GetResult();

    public IReadOnlyList<SymbolSearchHit> SearchSymbols(string query, int limit = 24) =>
        _catalog.Search(query, limit);

    public async Task<SymbolSnapshot?> EnsureSymbolAsync(string name, CancellationToken ct)
    {
        var normalized = name.Trim().ToUpperInvariant();
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        LiveSymbol? existingSymbol;
        lock (_gate)
        {
            existingSymbol = _symbols.FirstOrDefault(s => s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        }

        if (existingSymbol is not null)
        {
            await TryLoadZoneHistoryAsync(existingSymbol, ct);
            lock (_gate)
            {
                existingSymbol = _symbols.FirstOrDefault(s => s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
                return existingSymbol is null ? null : ToSnapshot(existingSymbol);
            }
        }

        if (!IndexUniverse.IsIndex(normalized) && !_catalog.Contains(normalized))
        {
            return null;
        }

        IndexUniverse.TryRegisterEquity(normalized, out _);
        QuoteSnap? quote = null;
        if (Broker.HasSession && !IndexUniverse.IsIndex(normalized))
        {
            try
            {
                quote = await Broker.GetBoardQuoteAsync(normalized, ct);
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "Broker quote unavailable while adding {Symbol}", normalized);
            }
        }

        var seedRow = _store.LoadOrSeed().FirstOrDefault(s => s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
        var fallbackLast = seedRow?.LastSeed ?? 100m;
        var fallbackOpen = seedRow?.TodayOpen ?? fallbackLast;
        var live = new LiveSymbol
        {
            Name = normalized,
            HighTwoDaysAgo = seedRow?.HighTwoDaysAgo ?? 0,
            LowTwoDaysAgo = seedRow?.LowTwoDaysAgo ?? 0,
            YesterdayHigh = seedRow?.YesterdayHigh ?? 0,
            YesterdayLow = seedRow?.YesterdayLow ?? 0,
            Last = quote?.Last > 0 ? quote.Last : fallbackLast,
            TodayOpen = quote?.Open > 0 ? quote.Open : fallbackOpen,
            PreviousClose = quote?.Close > 0 ? quote.Close : fallbackLast,
            InstrumentToken = quote?.InstrumentToken ?? 0,
            Exchange = string.IsNullOrWhiteSpace(quote?.Exchange) ? "NSE" : quote!.Exchange,
            Bid = quote?.Bid,
            Ask = quote?.Ask,
            Volume = quote?.Volume,
            OpenInterest = quote?.OpenInterest,
            DataTimestamp = quote?.Timestamp ?? DateTimeOffset.UtcNow,
        };

        lock (_gate)
        {
            var again = _symbols.FirstOrDefault(s => s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            if (again is not null)
            {
                return ToSnapshot(again);
            }

            _symbols.Add(live);
            _updatedAt = DateTimeOffset.UtcNow;
        }

        await TryLoadZoneHistoryAsync(live, ct);
        lock (_gate)
        {
            var added = _symbols.FirstOrDefault(s => s.Name.Equals(normalized, StringComparison.OrdinalIgnoreCase));
            return added is null ? null : ToSnapshot(added);
        }
    }

    public async Task<ChartResponse?> ChartAsync(
        string name,
        string interval,
        CancellationToken ct,
        ChartLoadDepth depth = ChartLoadDepth.Full)
    {
        LiveSymbol? symbol;
        lock (_gate)
        {
            symbol = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }
        if (symbol is null)
        {
            var ensured = await EnsureSymbolAsync(name, ct);
            if (ensured is null)
            {
                return null;
            }

            lock (_gate)
            {
                symbol = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (symbol is null)
        {
            return null;
        }

        var mapped = interval switch
        {
            "1m" or "minute" => "minute",
            "15m" or "15minute" => "15minute",
            "1h" or "60minute" => "60minute",
            "1D" or "day" => "day",
            _ => "5minute",
        };

        var cacheKey = ChartCacheKey(name, mapped, depth);
        if (IndexUniverse.IsIndex(name) && mapped != "day")
        {
            lock (_gate)
            {
                var snapForPurge = ToSnapshot(symbol);
                if (snapForPurge.Last > 0)
                {
                    PurgeMisalignedIndexChartCache(name, mapped, snapForPurge.Last, depth);
                }
            }
        }

        // For Mid depth, also accept a recent Full depth Dhan cache as a fast path.
        // Mid depth chart loading takes ~25s (Dhan multi-day intraday), so when Full has
        // already loaded the same data we avoid the duplicate heavy API call.
        var cacheKeyForMidFallback = depth == ChartLoadDepth.Mid && IndexUniverse.IsIndex(name) && mapped != "day"
            ? ChartCacheKey(name, mapped, ChartLoadDepth.Full)
            : null;
        var midFallbackHit = cacheKeyForMidFallback != null
            && _chartResponseCache.TryGetValue(cacheKeyForMidFallback, out var midFallback)
            && midFallback.Chart.Candles.Count >= 8
            && (DateTimeOffset.UtcNow - midFallback.SavedAt).TotalMinutes < 3
            && midFallback.Chart.ChartSource == ChartSource.Dhan;

        if ((depth == ChartLoadDepth.Full || midFallbackHit)
            && _chartResponseCache.TryGetValue(midFallbackHit ? cacheKeyForMidFallback! : cacheKey, out var warm)
            && warm.Chart.Candles.Count >= 8
            && (DateTimeOffset.UtcNow - warm.SavedAt).TotalMinutes < 3
            && (!UseDhanChartData || warm.Chart.ChartSource == ChartSource.Dhan))
        {
            lock (_gate)
            {
                var snap = ToSnapshot(symbol);
                var anchor = ResolveChartPriceAnchor(name);
                if (anchor <= 0)
                {
                    anchor = snap.Last;
                }

                var candles = warm.Chart.Candles;
                if (warm.Chart.ChartSource != ChartSource.Dhan
                    && IndexUniverse.IsIndex(name)
                    && mapped != "day"
                    && anchor > 0
                    && !IndexChartAlignedWithLtp(candles, anchor, 0.0035m))
                {
                    candles = AlignIndexChartBarsToLive(candles, anchor);
                    candles = SanitizeBars(candles, anchor, mapped, snap.TodayOpen);
                }
                else if (warm.Chart.ChartSource == ChartSource.Dhan && anchor > 0)
                {
                    candles = SanitizeBars(candles, anchor, mapped, snap.TodayOpen, dhanFaithful: true);
                }

                var displayLast = anchor > 0 ? anchor : snap.Last;
                var warmSource = warm.Chart.ChartSource;
                if (warmSource == ChartSource.Dhan)
                {
                    warmSource = ChartDhanParity.EnforceDhanChartSource(
                        warmSource,
                        ChartDhanParity.DhanBarProvenance.TrustedDhanCacheReplay,
                        candles.Count,
                        _log);
                }

                var warmed = FinalizeIndexChartResponse(
                    new ChartResponse(
                        snap.Name,
                        candles,
                        displayLast,
                        snap.B2,
                        snap.B1,
                        snap.S,
                        snap.S1,
                        snap.S2,
                        warmSource),
                    name,
                    mapped);
                LogDhanDisplaySourceMismatch(warmed, name, mapped);
                return warmed;
            }
        }
        else if (UseDhanChartData
            && depth == ChartLoadDepth.Full
            && _chartResponseCache.TryGetValue(cacheKey, out var rejectedWarm)
            && rejectedWarm.Chart.Candles.Count >= 8
            && (DateTimeOffset.UtcNow - rejectedWarm.SavedAt).TotalMinutes < 3
            && rejectedWarm.Chart.ChartSource != ChartSource.Dhan)
        {
            _log.LogWarning(
                "Chart {Name} {Interval}: Dhan display mode rejected warm cache (source {Source}, {Bars} bars).",
                name,
                mapped,
                rejectedWarm.Chart.ChartSource,
                rejectedWarm.Chart.Candles.Count);
        }

        if (UseDhanChartData
            && IndexUniverse.IsIndex(name)
            && mapped != "day"
            && _dhan?.IsChartsRateLimited() == true)
        {
            var offline = TryEmptyDhanFallback(symbol, name, mapped, depth);
            if (offline is { Candles.Count: >= 8 })
            {
                var offlineFinal = FinalizeIndexChartResponse(offline, name, mapped);
                LogDhanDisplaySourceMismatch(offlineFinal, name, mapped);
                _log.LogInformation(
                    "Chart {Name} {Interval}: Dhan rate-limited — served {Bars} bars from offline cache.",
                    name,
                    mapped,
                    offlineFinal.Candles.Count);
                return offlineFinal;
            }
        }

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var budgetTimeout = depth switch
        {
            ChartLoadDepth.Fast => TimeSpan.FromSeconds(18),
            ChartLoadDepth.Mid  => TimeSpan.FromSeconds(35),
            _                   => ChartRequestBudget,
        };
        budget.CancelAfter(budgetTimeout);
        try
        {
            var built = await ChartAsyncCore(symbol, name, mapped, depth, budget.Token);
            var finalized = FinalizeIndexChartResponse(built, name, mapped);
            LogDhanDisplaySourceMismatch(finalized, name, mapped);
            return finalized;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (_chartResponseCache.TryGetValue(cacheKey, out var cached) && cached.Chart.Candles.Count >= 8)
            {
                if (UseDhanChartData && cached.Chart.ChartSource != ChartSource.Dhan)
                {
                    _log.LogWarning(
                        "Chart {Name} {Interval} timed out; stale non-Dhan cache rejected (source {Source}).",
                        name,
                        mapped,
                        cached.Chart.ChartSource);
                }
                else
                {
                    _log.LogWarning(
                        "Chart {Name} {Interval} timed out after {Seconds}s; serving {Bars} cached bars ({Age:F0}s old).",
                        name,
                        mapped,
                        budgetTimeout.TotalSeconds,
                        cached.Chart.Candles.Count,
                        (DateTimeOffset.UtcNow - cached.SavedAt).TotalSeconds);
                    var timeoutChart = FinalizeIndexChartResponse(cached.Chart, name, mapped);
                    LogDhanDisplaySourceMismatch(timeoutChart, name, mapped);
                    return timeoutChart;
                }
            }

            if (UseDhanChartData)
            {
                _log.LogWarning(
                    "Chart {Name} {Interval} timed out after {Seconds}s; no Dhan cache — empty response.",
                    name,
                    mapped,
                    budgetTimeout.TotalSeconds);
                return TryEmptyDhanFallback(symbol, name, mapped, depth) ?? EmptyDhanChartResponse(symbol);
            }

            _log.LogWarning("Chart {Name} {Interval} timed out after {Seconds}s; using fallback bars.", name, mapped, budgetTimeout.TotalSeconds);
            return FinalizeIndexChartResponse(BuildChartFallback(symbol, mapped), name, mapped);
        }
    }

    private ChartResponse FinalizeIndexChartResponse(ChartResponse chart, string name, string mapped)
    {
        if (!IndexUniverse.IsIndex(name) || mapped == "day" || chart.Candles.Count == 0)
        {
            return chart;
        }

        var anchor = ResolveChartPriceAnchor(name);
        if (anchor <= 0)
        {
            anchor = chart.Last;
        }

        if (anchor <= 0)
        {
            return chart;
        }

        if (chart.ChartSource == ChartSource.Dhan)
        {
            return chart with { Last = anchor };
        }

        if (IndexChartAlignedWithLtp(chart.Candles, anchor, 0.0035m))
        {
            return chart with { Last = anchor };
        }

        var lastClose = chart.Candles[^1].Close;
        var bars = AlignIndexChartBarsToLive(chart.Candles, anchor);
        bars = SanitizeBars(bars, anchor, mapped, sessionOpen: 0);
        if (lastClose > 0 && Math.Abs(bars[^1].Close - anchor) / anchor > 0.004m)
        {
            _log.LogWarning(
                "Index chart {Name} {Interval} finalize: LTP {Ltp:0.##}, last bar {Bar:0.##} (was {Was:0.##}).",
                name,
                mapped,
                anchor,
                bars[^1].Close,
                lastClose);
        }

        return chart with { Candles = bars, Last = anchor, ChartSource = chart.ChartSource };
    }

    private static string ChartCacheKey(string name, string mapped, ChartLoadDepth depth) =>
        $"{name.ToUpperInvariant()}|{mapped}|{depth}";

    private List<DayCandle> TrySeedIndexChartFromLocalCache(
        string name,
        string mapped,
        ChartLoadDepth depth,
        DateTimeOffset fromIst,
        DateTimeOffset toIst)
    {
        var anchor = ResolveChartPriceAnchor(name);
        var merged = DhanIntradayDiskCache.TryLoad(name, mapped, fromIst, toIst).ToList();
        var cacheKey = ChartCacheKey(name, mapped, depth);
        if (_chartResponseCache.TryGetValue(cacheKey, out var warm)
            && warm.Chart.ChartSource == ChartSource.Dhan
            && warm.Chart.Candles.Count >= 8)
        {
            merged = MergeDayCandles(merged, DayCandlesFromBars(warm.Chart.Candles));
        }

        merged = merged
            .Where(c => c.Time >= fromIst && c.Time <= toIst)
            .OrderBy(c => c.Time)
            .ToList();
        if (merged.Count < 8 || anchor <= 0)
        {
            return merged;
        }

        if (_dhan?.IsChartsRateLimited() != true)
        {
            var lastBarDay = NseCashSession.BarIstDate(merged[^1].Time.ToUnixTimeSeconds());
            var minFreshDay = NseCashSession.LastTradedSessionDate().AddDays(-14);
            if (lastBarDay < minFreshDay)
            {
                _log.LogWarning(
                    "Index chart cache for {Name} rejected (last bar {Day} older than {MinDay}).",
                    name,
                    lastBarDay,
                    minFreshDay);
                return [];
            }
        }

        var tail = merged.TakeLast(Math.Min(24, merged.Count)).Select(c => c.Close).Where(c => c > 0).OrderBy(c => c).ToList();
        if (tail.Count == 0)
        {
            return [];
        }

        var median = tail[tail.Count / 2];
        var lastClose = merged[^1].Close;
        var maxDrift = NseCashSession.IsLiveIntradayWindowNow() ? 0.012m : 0.04m;
        var refClose = NseCashSession.IsLiveIntradayWindowNow() ? median : (lastClose > 0 ? lastClose : median);
        if (refClose > 0 && Math.Abs(refClose - anchor) / anchor > maxDrift)
        {
            _log.LogWarning(
                "Index chart cache for {Name} rejected (ref {Ref:0.##} vs LTP {Anchor:0.##}, marketOpen={Open}).",
                name,
                refClose,
                anchor,
                NseCashSession.IsLiveIntradayWindowNow());
            return [];
        }

        return merged;
    }

    private static bool IndexChartAlignedWithLtp(IReadOnlyList<ChartBar> bars, decimal ltp, decimal maxDrift = 0.009m)
    {
        if (bars.Count == 0 || ltp <= 0)
        {
            return false;
        }

        var today = NseCashSession.IstToday();
        var todayCloses = bars
            .Where(b => NseCashSession.BarIstDate(b.Time) == today)
            .Select(b => b.Close)
            .Where(c => c > 0)
            .ToList();
        var sample = (todayCloses.Count >= 4
                ? todayCloses.TakeLast(Math.Min(24, todayCloses.Count))
                : bars.Select(b => b.Close).Where(c => c > 0).TakeLast(Math.Min(24, bars.Count)))
            .OrderBy(c => c)
            .ToList();
        if (sample.Count == 0)
        {
            return false;
        }

        var median = sample[sample.Count / 2];
        if (Math.Abs(median - ltp) / ltp > maxDrift)
        {
            return false;
        }

        var tail = bars[^1].Close;
        return tail > 0 && Math.Abs(tail - ltp) / ltp <= maxDrift;
    }

    /// <summary>
    /// When live index LTP moved but REST/Dhan or warm-cache candles are still on an older uniform price level
    /// (e.g. rate-limited morning slice vs afternoon LTP), rescale all OHLC to match the board anchor.
    /// </summary>
    private static List<ChartBar> AlignIndexChartBarsToLive(IReadOnlyList<ChartBar> bars, decimal ltp)
    {
        if (bars.Count == 0 || ltp <= 0)
        {
            return bars.ToList();
        }

        if (IndexChartAlignedWithLtp(bars, ltp, 0.0035m))
        {
            return bars.ToList();
        }

        var sessionScaled = ChartBarSanitizer.TryRescaleStaleSessionToLive(bars, ltp);
        if (IndexChartAlignedWithLtp(sessionScaled, ltp, 0.0035m))
        {
            return sessionScaled;
        }

        var rescaled = ChartBarSanitizer.TryRescaleUniformDrift(sessionScaled, ltp);
        if (IndexChartAlignedWithLtp(rescaled, ltp, 0.012m))
        {
            return rescaled;
        }

        return SyncTailBarToLive(bars, ltp, "5minute");
    }

    private void PurgeMisalignedIndexChartCache(string name, string mapped, decimal ltp, ChartLoadDepth depth)
    {
        if (ltp <= 0)
        {
            return;
        }

        foreach (var key in new[]
                 {
                     ChartCacheKey(name, mapped, ChartLoadDepth.Fast),
                     ChartCacheKey(name, mapped, ChartLoadDepth.Mid),
                     ChartCacheKey(name, mapped, ChartLoadDepth.Full),
                 })
        {
            if (_chartResponseCache.TryGetValue(key, out var warm)
                && !IndexChartAlignedWithLtp(warm.Chart.Candles, ltp, 0.012m))
            {
                _chartResponseCache.TryRemove(key, out _);
            }
        }
    }

    private List<ChartBar> ReconcileIndexChartWithLive(
        IReadOnlyList<ChartBar> bars,
        SymbolSnapshot snap,
        string mapped)
    {
        var anchor = ResolveChartPriceAnchor(snap.Name);
        if (anchor <= 0)
        {
            anchor = snap.Last;
        }

        if (bars.Count == 0 || anchor <= 0 || IndexChartAlignedWithLtp(bars, anchor, 0.0035m))
        {
            return bars.ToList();
        }

        if (!IndexChartAlignedWithLtp(bars, anchor, 0.0035m))
        {
            var aligned = AlignIndexChartBarsToLive(bars, anchor);
            if (IndexChartAlignedWithLtp(aligned, anchor, 0.012m))
            {
                return aligned;
            }

            bars = aligned;
        }

        var today = NseCashSession.IstToday();
        var hist = bars.Where(b => NseCashSession.BarIstDate(b.Time) < today).ToList();
        List<IntradayTickBuilder.Tick> ticks;
        lock (_gate)
        {
            if (!_intradayTicks.TryGetValue(snap.Name, out ticks!) || ticks.Count < 6)
            {
                return SyncTailBarToLive(bars, anchor, mapped);
            }
        }

        var sessionOpen = snap.TodayOpen > 0 ? snap.TodayOpen : snap.PreviousClose;
        var todayBars = IntradayTickBuilder.BuildBars(ticks, mapped, sessionOpen);
        if (todayBars.Count >= 4)
        {
            var merged = ChartSessionMerger.MergeHistoricalWithToday(hist, todayBars);
            if (IndexChartAlignedWithLtp(merged, anchor, 0.02m))
            {
                return merged;
            }
        }

        return SyncTailBarToLive(bars, anchor, mapped);
    }

    private async Task<ChartResponse> ChartAsyncCore(
        LiveSymbol symbol,
        string name,
        string mapped,
        ChartLoadDepth depth,
        CancellationToken ct)
    {
        IReadOnlyList<DayCandle> live = [];
        var chartSource = ChartSource.Synthetic;
        var seedToken = symbol.InstrumentToken > 0
            ? symbol.InstrumentToken
            : IndexUniverse.DefaultInstrumentToken(symbol.Name);
        var exchange = string.IsNullOrWhiteSpace(symbol.Exchange)
            ? IndexUniverse.DefaultExchange(symbol.Name)
            : symbol.Exchange;
        var resolvedExchange = exchange;
        var chartToken = seedToken;
        var dhanCharts = _dhan?.CanLoadCharts(name) == true;
        var loadedFromDhanBroker = false;
        var loadedDhanResampled = false;
        if (dhanCharts || (Broker.HasSession && (seedToken != 0 || IndexUniverse.IsIndex(name))))
        {
            var exchanges = IndexUniverse.ChartExchanges(symbol.Name, exchange);
            // For Dhan-backed symbols the security ID is resolved by name inside GetBoardCandlesAsync,
            // so the token value does not change the API call. Guard against duplicate requests:
            // once Dhan has been attempted we break rather than issuing an identical second call.
            var dhanAlreadyTried = false;
            foreach (var tryToken in IndexUniverse.ChartInstrumentTokens(symbol.Name, seedToken))
            {
                // Skip redundant Dhan retries — the same HTTP call would be made again.
                if (dhanAlreadyTried && dhanCharts)
                {
                    break;
                }

                var loaded = await LoadBrokerIntradayCandlesAsync(symbol.Name, mapped, exchanges, tryToken, depth, ct);
                if (dhanCharts)
                {
                    dhanAlreadyTried = true;
                }

                if (loaded.Candles.Count == 0)
                {
                    continue;
                }

                live = loaded.Candles;
                loadedFromDhanBroker = loaded.FromDhan;
                loadedDhanResampled = loaded.DhanResampled;
                chartToken = tryToken;
                resolvedExchange = loaded.Exchange;
                _log.LogInformation(
                    "Chart {Name} {Interval} token={Token} bars={Bars}",
                    name,
                    mapped,
                    tryToken,
                    live.Count);
                break;
            }
        }

        SymbolSnapshot snap;
        lock (_gate)
        {
            snap = ToSnapshot(symbol);
            if (symbol.Last > 0)
            {
                RecordIntradayTick(symbol.Name, symbol.Last, symbol.TodayOpen);
            }
        }

        if (IndexUniverse.IsIndex(name) && mapped != "day" && snap.Last > 0)
        {
            PurgeMisalignedIndexChartCache(name, mapped, snap.Last, depth);
        }

        var loadedFromDhan = loadedFromDhanBroker && live.Count > 0 && !loadedDhanResampled;
        var dhanChartFaithful = loadedFromDhan;
        var dhanProvenance = new ChartDhanParity.DhanBarProvenance(
            LoadedFromNativeDhanInterval: loadedFromDhan,
            Resampled: loadedDhanResampled,
            TickBuilt: false,
            MStockOrBrokerMerge: false,
            SyntheticPath: false,
            MixedCacheMerge: false);
        if (loadedFromDhan)
        {
            chartSource = ChartSource.Dhan;
        }
        else if (loadedDhanResampled)
        {
            chartSource = ChartSource.Synthetic;
        }
        else if (live.Count > 0 && Broker.HasSession)
        {
            chartSource = ChartSource.MStock;
            dhanProvenance = dhanProvenance with { MStockOrBrokerMerge = true, LoadedFromNativeDhanInterval = false };
        }

        List<ChartBar> bars;
        if (live.Count > 0)
        {
            bars = BrokerQuoteGate.FilterBrokerIntradayBars(
                ChartSessionMerger.ToBars(live),
                mapped,
                dhanChartFaithful);
            if (!loadedFromDhan && snap.Last > 0 && mapped != "day")
            {
                bars = ChartBarSanitizer.TrimIntradayHistoryToLiveAnchor(bars, snap.Last);
            }

            if (!dhanChartFaithful && MarketDataReady && mapped != "day")
            {
                var nowIst = ChartSessionMerger.IstNow();
                var expectedToday = ChartSessionMerger.MinExpectedTodayBars(nowIst, mapped);
                var todayInHistorical = CountTodayBars(bars);
                var needsSessionMerge = todayInHistorical + 1 < expectedToday
                    || bars.Count < Math.Max(12, expectedToday);
                if (needsSessionMerge && bars.Count <= 180)
                {
                    bars = await MergeBrokerTodaySessionAsync(
                        symbol.Name,
                        snap,
                        mapped,
                        resolvedExchange,
                        chartToken,
                        bars,
                        ct);
                }
            }
        }
        else if (mapped == "day" && symbol.Candles.Count > 0)
        {
            bars = symbol.Candles
                .GroupBy(c => c.Time.ToUnixTimeSeconds())
                .Select(g => g.Last())
                .OrderBy(c => c.Time)
                .Select(c => new ChartBar(c.Time.ToUnixTimeSeconds(), c.Open, c.High, c.Low, c.Close))
                .ToList();
        }
        else if (MarketDataReady)
        {
            bars = await ResolveTodayBarsAsync(name, snap, mapped, exchange, chartToken, [], ct);
            if (UseDhanChartData && live.Count == 0 && bars.Count > 0)
            {
                dhanProvenance = dhanProvenance with
                {
                    LoadedFromNativeDhanInterval = mapped == "minute",
                    Resampled = mapped != "minute",
                    SyntheticPath = false,
                };
                chartSource = mapped == "minute" ? ChartSource.Dhan : ChartSource.Synthetic;
                dhanChartFaithful = chartSource == ChartSource.Dhan;
            }
        }
        else if (UseDhanChartData)
        {
            bars = ChartSessionMerger.BuildCurrentBar(snap, mapped, snap.Last);
            chartSource = ChartSource.Synthetic;
            dhanProvenance = dhanProvenance with { SyntheticPath = true, LoadedFromNativeDhanInterval = false };
        }
        else
        {
            bars = BuildSyntheticIntraday(snap, mapped, depth);
            chartSource = ChartSource.Synthetic;
            dhanProvenance = dhanProvenance with { SyntheticPath = true };
        }

        if (mapped != "day")
        {
            bars = ChartSessionMerger.TrimIntradayBarsBeforeSessionOpen(bars);
            bars = TrimPostMarketIntradayBars(bars);
            bars = ChartSessionMerger.FilterIntradayToTradingCalendar(bars);
            bars = ChartSessionMerger.TrimIntradayAfterLastTradedSession(bars);
            if (!dhanChartFaithful && mapped is not "minute")
            {
                bars = ChartSessionMerger.EnsureInterval(bars, mapped);
            }

            if (snap.Last > 0 && !dhanChartFaithful)
            {
                bars = ChartBarSanitizer.TryRescaleUniformDrift(bars, snap.Last);
                if (loadedFromDhan)
                {
                    bars = SyncTailBarToLive(bars, snap.Last, mapped);
                }
                else
                {
                    bars = ChartBarSanitizer.FilterChartBarsToLiveAnchor(bars, snap.Last);
                }
            }
        }

        bars = SanitizeBars(bars, snap.Last, mapped, snap.TodayOpen, dhanChartFaithful);
        if (!dhanChartFaithful && IndexUniverse.IsIndex(name) && mapped != "day" && bars.Count > 0)
        {
            bars = ChartSessionMerger.EnsureInterval(bars, mapped);
            bars = bars
                .GroupBy(b => b.Time)
                .Select(g => g.Last())
                .OrderBy(b => b.Time)
                .ToList();
        }
        else if (dhanChartFaithful)
        {
            bars = bars
                .GroupBy(b => b.Time)
                .Select(g => g.Last())
                .OrderBy(b => b.Time)
                .ToList();
        }

        if (mapped != "day"
            && MarketDataReady
            && NseCashSession.IsTradingDay(NseCashSession.IstToday()))
        {
            var nowIst = ChartSessionMerger.IstNow();
            var expectedToday = ChartSessionMerger.MinExpectedTodayBars(nowIst, mapped);
            var todayCount = CountTodayBars(bars);
            // For non-faithful sources use the existing threshold (8).
            // For faithful Dhan data, also trigger when today is significantly below expected
            // (e.g. app restarted mid-session — Dhan intraday only had bars from restart time).
            var todayThreshold = dhanChartFaithful
                ? Math.Max(8, expectedToday * 2 / 3)   // faithful but missing >1/3 of today → backfill
                : (IndexUniverse.IsIndex(name) ? Math.Max(8, expectedToday / 2) : 8);
            _log.LogDebug("BACKFILL_CHECK {Name} {Interval}: todayCount={TC} expected={E} threshold={TH} faithful={F}",
                name, mapped, todayCount, expectedToday, todayThreshold, dhanChartFaithful);
            if (expectedToday > 1 && todayCount + 1 < expectedToday && todayCount < todayThreshold)
            {
                var sessionBars = await TryLoadTodaySessionBarsAsync(
                    symbol.Name,
                    resolvedExchange.Length > 0 ? resolvedExchange : exchange,
                    chartToken,
                    mapped,
                    ct);
                _log.LogDebug("BACKFILL_RESULT {Name} {Interval}: sessionBars={SB} todayCount={TC}", name, mapped, sessionBars.Count, todayCount);
                if (sessionBars.Count > todayCount)
                {
                    _log.LogWarning(
                        "Chart {Name} {Interval} backfilled today: had {Had}, expected ~{Expected}, loaded {Loaded}.",
                        name,
                        mapped,
                        todayCount,
                        expectedToday,
                        sessionBars.Count);
                    bars = ChartSessionMerger.MergeHistoricalWithToday(bars, sessionBars);
                    bars = BrokerQuoteGate.FilterBrokerIntradayBars(bars, mapped, dhanChartFaithful);
                    bars = SanitizeBars(bars, snap.Last, mapped, snap.TodayOpen, dhanChartFaithful);
                }
            }
        }

        if (mapped != "day" && bars.Count < 8 && !MarketDataReady && !UseDhanChartData)
        {
            var synthetic = BuildSyntheticIntraday(snap, mapped, depth);
            if (synthetic.Count > bars.Count)
            {
                bars = synthetic;
            }
        }

        if (bars.Count == 0)
        {
            if (UseDhanChartData)
            {
                return TryEmptyDhanFallback(symbol, name, mapped, depth) ?? EmptyDhanChartResponse(symbol);
            }

            return BuildChartFallback(symbol, mapped);
        }

        if (IndexUniverse.IsIndex(name) && mapped != "day")
        {
            lock (_gate)
            {
                snap = ToSnapshot(symbol);
            }

            if (!dhanChartFaithful)
            {
                bars = await BackfillIndexTodayFromRecordedTicksAsync(name, snap, mapped, bars, ct);
                lock (_gate)
                {
                    snap = ToSnapshot(symbol);
                }

                bars = ReconcileIndexChartWithLive(bars, snap, mapped);
                if (snap.Last > 0 && NseCashSession.IsLiveIntradayWindowNow())
                {
                    bars = SyncTailBarToLive(bars, snap.Last, mapped);
                }
            }

            bars = SanitizeBars(bars, snap.Last, mapped, snap.TodayOpen, dhanChartFaithful);
        }

        var cacheKeyForWarm = ChartCacheKey(name, mapped, depth);
        if (!dhanChartFaithful
            && _chartResponseCache.TryGetValue(cacheKeyForWarm, out var warm)
            && warm.Chart.Candles.Count > bars.Count
            && bars.Count < Math.Max(48, warm.Chart.Candles.Count / 2)
            && IndexChartAlignedWithLtp(warm.Chart.Candles, snap.Last, 0.0035m))
        {
            bars = ChartSessionMerger.MergeHistoricalWithToday(warm.Chart.Candles, bars);
            bars = BrokerQuoteGate.FilterBrokerIntradayBars(bars, mapped, dhanChartFaithful);
            bars = SanitizeBars(bars, snap.Last, mapped, snap.TodayOpen, dhanChartFaithful);
            _log.LogInformation(
                "Chart {Name} {Interval} warmed from memory cache ({Had} → {Out} bars).",
                name,
                mapped,
                warm.Chart.Candles.Count,
                bars.Count);
        }
        else if (!dhanChartFaithful && IndexUniverse.IsIndex(name) && mapped != "day" && bars.Count < 24)
        {
            var disk = IndexChartDiskCache.TryLoad(name, mapped);
            if (disk is { Count: >= 24 })
            {
                bars = ChartSessionMerger.MergeHistoricalWithToday(disk, bars);
                bars = BrokerQuoteGate.FilterBrokerIntradayBars(bars, mapped, dhanChartFaithful);
                bars = SanitizeBars(bars, snap.Last, mapped, snap.TodayOpen, dhanChartFaithful);
                _log.LogInformation(
                    "Chart {Name} {Interval} warmed from disk ({Out} bars).",
                    name,
                    mapped,
                    bars.Count);
            }
        }

        if (IndexUniverse.IsIndex(name) && mapped != "day" && bars.Count > 0)
        {
            lock (_gate)
            {
                snap = ToSnapshot(symbol);
            }
        }

        var chartAnchor = IndexUniverse.IsIndex(name) ? ResolveChartPriceAnchor(name) : snap.Last;
        if (chartAnchor <= 0)
        {
            chartAnchor = snap.Last;
        }

        if (!dhanChartFaithful
            && IndexUniverse.IsIndex(name)
            && mapped != "day"
            && chartAnchor > 0
            && bars.Count > 0
            && !IndexChartAlignedWithLtp(bars, chartAnchor, 0.0035m))
        {
            var lastClose = bars[^1].Close;
            bars = AlignIndexChartBarsToLive(bars, chartAnchor);
            bars = SanitizeBars(bars, chartAnchor, mapped, snap.TodayOpen);
            if (lastClose > 0 && !IndexChartAlignedWithLtp(bars, chartAnchor, 0.0035m))
            {
                _log.LogWarning(
                    "Chart {Name} still misaligned after LTP rescale (LTP {Ltp:0.##}, last bar {Was:0.##}).",
                    name,
                    chartAnchor,
                    bars[^1].Close);
            }
            else if (lastClose > 0)
            {
                _log.LogWarning(
                    "Chart {Name} aligned to LTP {Ltp:0.##} (was {Was:0.##}) — stale candles scaled to match live index.",
                    name,
                    chartAnchor,
                    lastClose);
            }
        }

        chartAnchor = IndexUniverse.IsIndex(name) ? ResolveChartPriceAnchor(name) : snap.Last;
        if (chartAnchor <= 0)
        {
            chartAnchor = snap.Last;
        }

        if (IndexUniverse.IsIndex(name) && mapped != "day" && bars.Count >= 8)
        {
            bars = PatchIndexChartThroughLastTradedSession(name, mapped, bars, symbol);
        }

        if (!dhanChartFaithful
            && IndexUniverse.IsIndex(name)
            && mapped != "day"
            && bars.Count >= 16
            && IndexChartAlignedWithLtp(bars, chartAnchor))
        {
            IndexChartDiskCache.Save(name, mapped, bars);
        }

        // ── Historical synthesis for Dhan-supported indices (e.g. SENSEX) ───────────────
        // Dhan's /charts/intraday API only returns today's IST session for indices.
        // When we only have today's data (distinctTradingDays < minExpected) and depth is not Fast,
        // synthesize smooth intraday bars for prior sessions from Dhan daily candles.
        if (DhanIndexMap.IsSupportedIndex(name)
            && mapped != "day"
            && depth != ChartLoadDepth.Fast
            && _dhan?.CanLoadCharts(name) == true
            && bars.Count >= 8)
        {
            try
            {
                var ist3 = IndiaStandardTime.Zone;
                var todayDate3 = NseCashSession.IstToday();
                var distinctTradingDays = bars
                    .Select(b => DateOnly.FromDateTime(
                        TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), ist3).Date))
                    .Distinct()
                    .Count(d => NseCashSession.IsTradingDay(d));
                // For Mid depth we want ~3 sessions; Full ~6. Supplement if we have fewer than expected.
                var minExpectedSessions = depth == ChartLoadDepth.Mid ? 3 : 6;
                if (distinctTradingDays < minExpectedSessions)
                {
                    var nowIst3 = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist3);
                    // Pull historical OHLC from the zone archive — it already has up to 14
                    // verified sessions persisted to disk, so this is instant and never
                    // makes an API call that could exceed the chart budget or hit rate limits.
                    var archiveSessions = _zoneArchive.GetSessionsForChart(name, todayDate3);
                    // Convert archive sessions → DayCandle list (use 9:15 AM IST as the time stamp,
                    // matching what Dhan's daily chart returns for Indian market sessions).
                    var daily3 = archiveSessions.Select(s =>
                    {
                        var sessionStartIst = new DateTimeOffset(
                            DateTime.SpecifyKind(
                                s.TradeDate.ToDateTime(new TimeOnly(9, 15)),
                                DateTimeKind.Unspecified),
                            ist3.GetUtcOffset(s.TradeDate.ToDateTime(new TimeOnly(9, 15))));
                        return new DayCandle(sessionStartIst, s.Open, s.High, s.Low, s.Close);
                    }).ToList();
                    // Also try in-memory Dhan chart cache (populated by zone loading or prior chart
                    // fetches) and pick whichever has more data.
                    var dhanCached = _dhan.TryGetCachedDailyCandles(name);
                    if (dhanCached.Count > daily3.Count)
                    {
                        daily3 = dhanCached
                            .Where(c => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist3).Date) < todayDate3)
                            .ToList();
                    }
                    if (daily3.Count >= 1)
                    {
                        var synth3 = SynthesizeIntradayFromDailyCandles(
                            daily3, mapped, name, chartAnchor, nowIst3);
                        if (synth3.Count >= 8)
                        {
                            var synthBars = ChartSessionMerger.ToBars(synth3);
                            var combined3 = ChartSessionMerger.MergeHistoricalWithToday(synthBars, bars);
                            combined3 = BrokerQuoteGate.FilterBrokerIntradayBars(combined3, mapped, false);
                            if (combined3.Count > bars.Count)
                            {
                                _log.LogInformation(
                                    "Chart {Name} {Interval}: supplemented with {Synth} synthetic historical bars " +
                                    "({Days} prior sessions) → {Total} total bars.",
                                    name, mapped, synth3.Count, daily3.Count, combined3.Count);
                                bars = combined3;
                                dhanChartFaithful = false;
                                chartSource = ChartSource.Synthetic;
                                dhanProvenance = dhanProvenance with { SyntheticPath = true };
                            }
                        }
                    }
                }
            }
            catch (Exception synthEx3)
            {
                _log.LogWarning(synthEx3, "Chart {Name} {Interval}: historical synthesis supplement FAILED ({ExType}: {Msg}).",
                    name, mapped, synthEx3.GetType().Name, synthEx3.Message);
            }
        }

        if (bars.Count == 0)
        {
            if (UseDhanChartData)
            {
                return TryEmptyDhanFallback(symbol, name, mapped, depth) ?? EmptyDhanChartResponse(symbol);
            }

            return BuildChartFallback(symbol, mapped);
        }

        lock (_gate)
        {
            snap = ToSnapshot(symbol);
            var displayLast = IndexUniverse.IsIndex(name) && ResolveChartPriceAnchor(name) > 0
                ? ResolveChartPriceAnchor(name)
                : snap.Last;
            var sealedSource = ChartDhanParity.EnforceDhanChartSource(chartSource, dhanProvenance, bars.Count, _log);
            if (sealedSource != chartSource)
            {
                _log.LogWarning(
                    "Chart {Name} {Interval}: ChartSource {Was} downgraded to {Now} (provenance assertion).",
                    name,
                    mapped,
                    chartSource,
                    sealedSource);
                chartSource = sealedSource;
                dhanChartFaithful = chartSource == ChartSource.Dhan;
            }

            var response = new ChartResponse(
                snap.Name,
                bars,
                displayLast,
                snap.B2,
                snap.B1,
                snap.S,
                snap.S1,
                snap.S2,
                chartSource);
            if (bars.Count >= 8
                && response.ChartSource == ChartSource.Dhan
                && ChartDhanParity.AssertAllBarsOriginatedFromDhan(dhanProvenance, bars.Count, _log)
                && (!IndexUniverse.IsIndex(name) || IndexChartAlignedWithLtp(bars, displayLast)))
            {
                _chartResponseCache[cacheKeyForWarm] = (response, DateTimeOffset.UtcNow);
            }
            else if (UseDhanChartData && bars.Count >= 8 && response.ChartSource != ChartSource.Dhan)
            {
                _log.LogWarning(
                    "Chart {Name} {Interval}: not caching {Bars} bars as Dhan (source {Source}).",
                    name,
                    mapped,
                    bars.Count,
                    response.ChartSource);
            }

            return response;
        }
    }

    private void LogDhanDisplaySourceMismatch(ChartResponse chart, string name, string mapped)
    {
        if (!UseDhanChartData || chart.ChartSource == ChartSource.Dhan)
        {
            return;
        }

        _log.LogWarning(
            "Dhan display mode: chart {Name} {Interval} returned source {Source} ({Bars} bars) — not pure Dhan.",
            name,
            mapped,
            chart.ChartSource,
            chart.Candles.Count);
    }

    private List<ChartBar>? TryMergeIndexTodayFromDhanWebSocketTicks(
        string name,
        SymbolSnapshot snap,
        string mapped,
        List<ChartBar> bars)
    {
        if (_dhanWsHealth?.IsHealthy(TimeSpan.FromSeconds(15)) != true)
        {
            return null;
        }

        List<IntradayTickBuilder.Tick> ticks;
        lock (_gate)
        {
            if (!_intradayTicks.TryGetValue(name, out ticks!) || ticks.Count < 8)
            {
                return null;
            }
        }

        var sessionOpen = snap.TodayOpen > 0 ? snap.TodayOpen : snap.PreviousClose;
        var tickBars = IntradayTickBuilder.BuildBars(ticks, mapped, sessionOpen);
        if (tickBars.Count < 4)
        {
            return null;
        }

        var today = NseCashSession.IstToday();
        var hist = bars.Where(b => NseCashSession.BarIstDate(b.Time) < today).ToList();
        var merged = ChartSessionMerger.MergeHistoricalWithToday(hist, tickBars);
        var anchor = ResolveChartPriceAnchor(name);
        if (anchor <= 0)
        {
            anchor = snap.Last;
        }

        merged = SanitizeBars(merged, anchor, mapped, snap.TodayOpen, dhanFaithful: true);
        _log.LogDebug(
            "Chart {Name} {Interval}: today's session from Dhan WebSocket ticks ({Bars} bars).",
            name,
            mapped,
            tickBars.Count);
        return merged;
    }

    public bool IsDhanWebSocketLive() => _dhanWsHealth?.IsHealthy(TimeSpan.FromSeconds(15)) == true;

    private async Task<List<ChartBar>> BackfillIndexTodayFromRecordedTicksAsync(
        string name,
        SymbolSnapshot snap,
        string mapped,
        List<ChartBar> bars,
        CancellationToken ct)
    {
        var wsMerged = TryMergeIndexTodayFromDhanWebSocketTicks(name, snap, mapped, bars);
        if (wsMerged is not null)
        {
            return wsMerged;
        }

        var nowIst = ChartSessionMerger.IstNow();
        var expected = ChartSessionMerger.MinExpectedTodayBars(nowIst, mapped);
        var todayCount = CountTodayBars(bars);
        var today = NseCashSession.IstToday();
        var lastToday = bars.LastOrDefault(b => NseCashSession.BarIstDate(b.Time) == today);
        var staleVsLtp = snap.Last > 0
            && lastToday is not null
            && Math.Abs(lastToday.Close - snap.Last) / snap.Last > 0.004m;
        if (todayCount + 2 >= expected && !staleVsLtp)
        {
            return bars;
        }

        if (staleVsLtp
            && _dhan?.CanLoadCharts(name) == true
            && !_dhan.IsChartsRateLimited())
        {
            var todayFrom = ChartSessionMerger.SessionStartIst(nowIst.Date);
            var fresh = await _dhan.GetBoardCandlesAsync(name, mapped, todayFrom, nowIst, ct);
            if (fresh.Count >= 8)
            {
                var hist = bars.Where(b => NseCashSession.BarIstDate(b.Time) < today).ToList();
                var todayBars = ChartSessionMerger.ToBars(
                    fresh.Where(c => c.Open > 0 && c.High >= c.Low).OrderBy(c => c.Time).ToList());
                bars = ChartSessionMerger.MergeHistoricalWithToday(hist, todayBars);
                _log.LogInformation(
                    "Chart {Name} {Interval}: refreshed today from Dhan ({Bars} bars, LTP {Ltp:0.##}).",
                    name,
                    mapped,
                    todayBars.Count,
                    snap.Last);
                return bars;
            }
        }

        List<IntradayTickBuilder.Tick> ticks;
        lock (_gate)
        {
            if (!_intradayTicks.TryGetValue(name, out ticks!) || ticks.Count < 4)
            {
                return bars;
            }
        }

        var tickBars = IntradayTickBuilder.BuildBars(ticks, mapped, snap.TodayOpen);
        if (tickBars.Count <= todayCount)
        {
            return bars;
        }

        var merged = ChartSessionMerger.MergeHistoricalWithToday(
            bars.Where(b => NseCashSession.BarIstDate(b.Time) < NseCashSession.IstToday()).ToList(),
            tickBars);
        return SanitizeBars(merged, snap.Last, mapped, snap.TodayOpen, dhanFaithful: true);
    }

    /// <summary>
    /// When Dhan is rate-limited, disk cache may end before the latest cash session.
    /// Synthesize missing session(s) from board LTP / OHLC so the chart shows the last traded day.
    /// </summary>
    private List<ChartBar> PatchIndexChartThroughLastTradedSession(
        string name,
        string mapped,
        List<ChartBar> bars,
        LiveSymbol symbol)
    {
        if (bars.Count == 0 || !IndexUniverse.IsIndex(name) || mapped == "day")
        {
            return bars;
        }

        var target = NseCashSession.LastTradedSessionDate();
        var lastDay = NseCashSession.BarIstDate(bars[^1].Time);
        if (lastDay >= target)
        {
            return bars;
        }

        SymbolSnapshot snap;
        lock (_gate)
        {
            snap = ToSnapshot(symbol);
        }

        var ist = IndiaStandardTime.Zone;
        var nowIst = ChartSessionMerger.IstNow();
        var missingDaily = new List<DayCandle>();
        var cursor = lastDay.AddDays(1);
        while (cursor <= target)
        {
            if (!NseCashSession.IsTradingDay(cursor))
            {
                cursor = cursor.AddDays(1);
                continue;
            }

            var archiveSessions = _zoneArchive.GetSessionsForChart(
                name,
                cursor.AddDays(1));
            var archive = archiveSessions.FirstOrDefault(s => s.TradeDate == cursor);
            decimal open;
            decimal high;
            decimal low;
            decimal close;
            if (archive.TradeDate == cursor && archive.Open > 0 && archive.Close > 0)
            {
                open = archive.Open;
                high = archive.High;
                low = archive.Low;
                close = archive.Close;
            }
            else if (cursor == target)
            {
                open = snap.TodayOpen > 0 ? snap.TodayOpen : snap.PreviousClose > 0 ? snap.PreviousClose : bars[^1].Close;
                close = snap.Last > 0 ? snap.Last : open;
                high = Math.Max(open, close);
                low = Math.Min(open, close);
                if (snap.YesterdayHigh > 0)
                {
                    high = Math.Max(high, snap.YesterdayHigh);
                }

                if (snap.YesterdayLow > 0)
                {
                    low = Math.Min(low, snap.YesterdayLow);
                }
            }
            else
            {
                var flat = bars[^1].Close > 0 ? bars[^1].Close : snap.Last;
                open = high = low = close = flat;
            }

            var sessionStart = new DateTimeOffset(
                DateTime.SpecifyKind(cursor.ToDateTime(new TimeOnly(9, 15)), DateTimeKind.Unspecified),
                ist.GetUtcOffset(cursor.ToDateTime(new TimeOnly(9, 15))));
            missingDaily.Add(new DayCandle(sessionStart, open, high, low, close));
            cursor = cursor.AddDays(1);
        }

        if (missingDaily.Count == 0)
        {
            return bars;
        }

        var anchor = ResolveChartPriceAnchor(name);
        if (anchor <= 0)
        {
            anchor = snap.Last;
        }

        var synth = SynthesizeIntradayFromDailyCandles(missingDaily, mapped, name, anchor, nowIst);
        if (synth.Count < 8)
        {
            return bars;
        }

        var merged = MergeDayCandles(DayCandlesFromBars(bars), synth);
        var patched = ChartSessionMerger.ToBars(merged);
        _log.LogInformation(
            "Chart {Name} {Interval}: patched {Missing} missing session(s) through {Target} ({Before} → {After} bars).",
            name,
            mapped,
            missingDaily.Count,
            target,
            bars.Count,
            patched.Count);
        return patched;
    }

    private ChartResponse EmptyDhanChartResponse(LiveSymbol symbol)
    {
        lock (_gate)
        {
            var snap = ToSnapshot(symbol);
            var anchor = IndexUniverse.IsIndex(symbol.Name) ? ResolveChartPriceAnchor(symbol.Name) : snap.Last;
            var displayLast = anchor > 0 ? anchor : snap.Last;
            return new ChartResponse(
                snap.Name,
                [],
                displayLast,
                snap.B2,
                snap.B1,
                snap.S,
                snap.S1,
                snap.S2,
                ChartSource.Dhan);
        }
    }

    private ChartResponse? TryEmptyDhanFallback(LiveSymbol symbol, string name, string mapped, ChartLoadDepth depth)
    {
        if (!UseDhanChartData || mapped == "day")
        {
            return null;
        }

        var lastSession = NseCashSession.LastTradedSessionDate();
        var lastSessionDate = lastSession.ToDateTime(TimeOnly.MinValue);
        var toIst = ChartSessionMerger.SessionEndIst(lastSessionDate);
        var lookbackDays = depth switch
        {
            ChartLoadDepth.Fast => 2,
            ChartLoadDepth.Mid => 6,
            _ => 12,
        };
        var fromIst = ChartSessionMerger.SessionStartIst(lastSessionDate.AddDays(-lookbackDays));

        List<ChartBar> bars = [];
        if (IndexUniverse.IsIndex(name))
        {
            var seeded = TrySeedIndexChartFromLocalCache(name, mapped, depth, fromIst, toIst);
            if (seeded.Count >= 8)
            {
                var anchor = ResolveChartPriceAnchor(name);
                bars = ChartSessionMerger.ToBars(SanitizeDhanIntradayCandles(seeded, name, mapped, anchor));
            }
            else
            {
                var disk = IndexChartDiskCache.TryLoad(name, mapped);
                if (disk is { Count: >= 8 })
                {
                    var lastDay = NseCashSession.BarIstDate(disk[^1].Time);
                    if (lastDay >= NseCashSession.LastTradedSessionDate().AddDays(-10))
                    {
                        bars = disk.ToList();
                    }
                }
            }
        }

        if (bars.Count < 8)
        {
            var cacheKey = ChartCacheKey(name, mapped, depth);
            if (_chartResponseCache.TryGetValue(cacheKey, out var warm)
                && warm.Chart.Candles.Count >= 8
                && warm.Chart.ChartSource == ChartSource.Dhan)
            {
                bars = warm.Chart.Candles.ToList();
            }
        }

        if (bars.Count < 8 && IndexUniverse.IsIndex(name) && _dhan?.IsChartsRateLimited() == true)
        {
            var disk = DhanIntradayDiskCache.TryLoad(name, mapped);
            if (disk.Count >= 8)
            {
                var anchor = ResolveChartPriceAnchor(name);
                bars = ChartSessionMerger.ToBars(SanitizeDhanIntradayCandles(disk, name, mapped, anchor));
            }
        }

        if (bars.Count < 8)
        {
            return null;
        }

        bars = ChartSessionMerger.FilterIntradayToTradingCalendar(bars);
        bars = ChartSessionMerger.TrimIntradayAfterLastTradedSession(bars);
        bars = BrokerQuoteGate.FilterBrokerIntradayBars(bars, mapped, dhanFaithful: true);
        if (IndexUniverse.IsIndex(name) && mapped != "day" && bars.Count >= 8)
        {
            bars = PatchIndexChartThroughLastTradedSession(name, mapped, bars, symbol);
            bars = ChartSessionMerger.FilterIntradayToTradingCalendar(bars);
            bars = ChartSessionMerger.TrimIntradayAfterLastTradedSession(bars);
            bars = BrokerQuoteGate.FilterBrokerIntradayBars(bars, mapped, dhanFaithful: true);
        }

        if (bars.Count < 8)
        {
            return null;
        }

        lock (_gate)
        {
            var snap = ToSnapshot(symbol);
            var displayLast = IndexUniverse.IsIndex(name) ? ResolveChartPriceAnchor(name) : snap.Last;
            if (displayLast <= 0)
            {
                displayLast = snap.Last;
            }

            if (IndexUniverse.IsIndex(name) && displayLast > 0 && IndexChartAlignedWithLtp(bars, displayLast, 0.006m))
            {
                bars = SyncTailBarToLive(bars, displayLast, mapped);
            }
            else if (IndexUniverse.IsIndex(name) && displayLast > 0)
            {
                bars = AlignIndexChartBarsToLive(bars, displayLast);
            }

            if (bars.Count >= 16 && IndexUniverse.IsIndex(name))
            {
                IndexChartDiskCache.Save(name, mapped, bars);
            }

            _log.LogInformation(
                "Chart {Name} {Interval}: serving {Bars} bars from offline/bundled cache (Dhan returned none).",
                name,
                mapped,
                bars.Count);
            return new ChartResponse(
                snap.Name,
                bars,
                displayLast,
                snap.B2,
                snap.B1,
                snap.S,
                snap.S1,
                snap.S2,
                ChartSource.Dhan);
        }
    }

    private ChartResponse BuildChartFallback(LiveSymbol symbol, string mapped, ChartLoadDepth depth = ChartLoadDepth.Full)
    {
        if (UseDhanChartData)
        {
            return TryEmptyDhanFallback(symbol, symbol.Name, mapped, depth) ?? EmptyDhanChartResponse(symbol);
        }

        lock (_gate)
        {
            var snap = ToSnapshot(symbol);
            List<ChartBar> bars;
            if (_intradayTicks.TryGetValue(symbol.Name, out var ticks) && ticks.Count > 0)
            {
                bars = IntradayTickBuilder.BuildBars(ticks, mapped, snap.TodayOpen);
            }
            else
            {
                bars = BuildSyntheticIntraday(snap, mapped, ChartLoadDepth.Full);
            }

            if (mapped != "day")
            {
                bars = ChartSessionMerger.TrimIntradayBarsBeforeSessionOpen(bars);
                bars = TrimPostMarketIntradayBars(bars);
            }

            bars = SanitizeBars(bars, snap.Last);
            if (bars.Count == 0)
            {
                bars = BuildSyntheticIntraday(snap, mapped, ChartLoadDepth.Full);
            }

            return new ChartResponse(
                snap.Name,
                bars,
                snap.Last,
                snap.B2,
                snap.B1,
                snap.S,
                snap.S1,
                snap.S2,
                ChartSource.Synthetic);
        }
    }

    /// <summary>Extended history for backtests (default chart API only keeps ~8 sessions on 5m).</summary>
    public async Task<ChartResponse?> ChartForBacktestAsync(
        string name,
        string interval,
        int lookbackCalendarDays,
        CancellationToken ct)
    {
        if (lookbackCalendarDays <= 0)
        {
            return await ChartAsync(name, interval, ct);
        }

        LiveSymbol? symbol;
        lock (_gate)
        {
            symbol = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        if (symbol is null)
        {
            return null;
        }

        var mapped = interval switch
        {
            "1m" or "minute" => "minute",
            "15m" or "15minute" => "15minute",
            "1h" or "60minute" => "60minute",
            "1D" or "day" => "day",
            _ => "5minute",
        };

        if (mapped == "day")
        {
            return await ChartAsync(name, interval, ct);
        }

        var token = symbol.InstrumentToken > 0
            ? symbol.InstrumentToken
            : IndexUniverse.DefaultInstrumentToken(symbol.Name);
        var exchange = string.IsNullOrWhiteSpace(symbol.Exchange)
            ? IndexUniverse.DefaultExchange(symbol.Name)
            : symbol.Exchange;
        var ist = IndiaStandardTime.Zone;
        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var toIst = new DateTimeOffset(
            nowIst.Date.AddHours(15).AddMinutes(30),
            ist.GetUtcOffset(nowIst.Date.AddHours(15).AddMinutes(30)));
        var fromIst = new DateTimeOffset(
            nowIst.Date.AddDays(-lookbackCalendarDays).AddHours(9).AddMinutes(15),
            ist.GetUtcOffset(nowIst.Date.AddDays(-lookbackCalendarDays).AddHours(9).AddMinutes(15)));

        IReadOnlyList<DayCandle> live = [];
        var resolvedExchange = exchange;
        if (Broker.HasSession && (token != 0 || IndexUniverse.IsIndex(symbol.Name)))
        {
            var exchanges = IndexUniverse.ChartExchanges(symbol.Name, exchange);

            var chunkDays = mapped is "minute" ? 3 : mapped.Contains("5") ? 5 : 10;
            foreach (var ex in exchanges)
            {
                try
                {
                    var attempt = await HistoricalChartLoader.LoadChunkedForBoardAsync(
                        Broker,
                        name,
                        ex,
                        token,
                        mapped,
                        fromIst,
                        toIst,
                        chunkDays,
                        ct);
                    if (attempt.Count > 0)
                    {
                        live = attempt;
                        resolvedExchange = ex;
                        break;
                    }
                }
                catch (Exception exn)
                {
                    _log.LogWarning(exn, "Backtest chart failed for {Name} {Exchange} {Interval}", name, ex, mapped);
                }
            }

            _log.LogInformation(
                "Backtest chart {Name} {Interval} lookback={Days}d token={Token} bars={Bars}",
                name,
                mapped,
                lookbackCalendarDays,
                token,
                live.Count);
        }

        SymbolSnapshot snap;
        lock (_gate)
        {
            snap = ToSnapshot(symbol);
        }

        List<ChartBar> bars;
        if (live.Count > 0)
        {
            bars = BrokerQuoteGate.FilterBrokerIntradayBars(ChartSessionMerger.ToBars(live), mapped);
        }
        else
        {
            return await ChartAsync(name, interval, ct);
        }

        bars = ChartSessionMerger.TrimIntradayBarsBeforeSessionOpen(bars);
        bars = SanitizeBars(bars, snap.Last, mapped);

        lock (_gate)
        {
            snap = ToSnapshot(symbol);
            return new ChartResponse(
                snap.Name,
                bars,
                snap.Last,
                snap.B2,
                snap.B1,
                snap.S,
                snap.S1,
                snap.S2,
                ChartSource.MStock);
        }
    }

    public async Task<OptionChartResponse?> OptionChartAsync(
        string underlying,
        DateTime expiry,
        decimal strike,
        string side,
        string interval,
        CancellationToken ct)
    {
        LiveSymbol? symbol;
        lock (_gate)
        {
            symbol = _symbols.FirstOrDefault(s => s.Name.Equals(underlying, StringComparison.OrdinalIgnoreCase));
        }
        if (symbol is null || strike <= 0 || expiry == default)
        {
            return null;
        }

        var dhanOnly = _dhan?.PreferDhanForDisplay == true && _dhan.IsActive;
        if (!dhanOnly && !Broker.HasSession)
        {
            return null;
        }

        var fromDhan = await TryBuildOptionChartFromDhanAsync(symbol, underlying, expiry, strike, side, interval, ct);
        if (fromDhan is not null)
        {
            return fromDhan;
        }

        if (dhanOnly)
        {
            return null;
        }

        var quote = await Broker.GetOptionQuoteAsync(underlying, expiry, strike, side, ct);
        if (quote is null || quote.InstrumentToken <= 0)
        {
            return null;
        }

        var optionLast = quote.Last > 0 ? quote.Last : quote.Close;
        if (optionLast <= 0)
        {
            return null;
        }

        var mapped = interval switch
        {
            "1m" or "minute" => "minute",
            "15m" or "15minute" => "15minute",
            "1h" or "60minute" => "60minute",
            "1D" or "day" => "day",
            _ => "5minute",
        };
        IReadOnlyList<DayCandle> candles = [];
        try
        {
            candles = await Broker.GetCandlesAsync(
                quote.Exchange,
                quote.InstrumentToken,
                mapped,
                ct);
        }
        catch (Exception exn)
        {
            _log.LogWarning(exn, "Option chart failed for {TradingSymbol} {Interval}", quote.TradingSymbol, mapped);
        }

        var bars = ChartSessionMerger.ToBars(candles);
        if (mapped != "day" && !ChartSessionMerger.LastBarIsToday(bars))
        {
            var ist = IndiaStandardTime.Zone;
            var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
            var sessionDate = nowIst.Date;
            var fromIst = new DateTimeOffset(
                sessionDate.AddHours(9).AddMinutes(15),
                ist.GetUtcOffset(sessionDate.AddHours(9).AddMinutes(15)));
            var toIst = new DateTimeOffset(
                sessionDate.AddHours(15).AddMinutes(30),
                ist.GetUtcOffset(sessionDate.AddHours(15).AddMinutes(30)));
            IReadOnlyList<DayCandle> todayCandles = [];
            try
            {
                todayCandles = await Broker.GetIntradayCandlesAsync(
                    quote.Exchange,
                    quote.InstrumentToken,
                    mapped,
                    ct);
                if (todayCandles.Count == 0 && mapped != "minute")
                {
                    todayCandles = await Broker.GetIntradayCandlesAsync(
                        quote.Exchange,
                        quote.InstrumentToken,
                        "minute",
                        ct);
                }

                if (todayCandles.Count == 0)
                {
                    todayCandles = await Broker.GetCandlesAsync(
                        quote.Exchange,
                        quote.InstrumentToken,
                        mapped,
                        fromIst,
                        toIst,
                        ct);
                }
            }
            catch (Exception exn)
            {
                _log.LogWarning(exn, "Today's option candles failed for {TradingSymbol}", quote.TradingSymbol);
            }

            var todayBars = mapped == "minute"
                ? ChartSessionMerger.ToBars(todayCandles)
                : ChartSessionMerger.ResampleToday(todayCandles, mapped);
            if (todayBars.Count > 0)
            {
                bars = ChartSessionMerger.MergeHistoricalWithToday(bars, todayBars);
            }
            else if (nowIst <= toIst)
            {
                var bucket = ChartSessionMerger.BucketStartIst(nowIst, ChartSessionMerger.StepMinutes(mapped));
                var open = quote.Open > 0 ? quote.Open : optionLast;
                var current = new ChartBar(
                    bucket.ToUnixTimeSeconds(),
                    open,
                    Math.Max(open, optionLast),
                    Math.Min(open, optionLast),
                    optionLast);
                bars = ChartSessionMerger.MergeHistoricalWithToday(bars, [current]);
            }
        }
        if (mapped != "day")
        {
            bars = ChartSessionMerger.TrimIntradayBarsBeforeSessionOpen(bars);
            if (mapped is not "minute")
            {
                bars = ChartSessionMerger.EnsureInterval(bars, mapped);
            }
        }

        bars = RoundChartBars(ChartBarSanitizer.SanitizeOptionBars(bars, mapped));
        // Strip broker phantom bars (identical OHLC forward-fills at session end).
        if (mapped != "day") bars = ChartSessionMerger.StripTrailingPhantomBars(bars);

        SymbolSnapshot snap;
        lock (_gate)
        {
            snap = ToSnapshot(symbol);
        }
        var expiryLabel = expiry.ToString("dd MMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        var right = side.Equals("PE", StringComparison.OrdinalIgnoreCase) ? "PE" : "CE";
        var name = $"{underlying.ToUpperInvariant()} {expiryLabel} {strike:0.##} {right}";
        return new OptionChartResponse(
            name,
            quote.TradingSymbol,
            bars,
            optionLast,
            quote.Open,
            quote.Close,
            snap.B2,
            snap.B1,
            snap.S,
            snap.S1,
            snap.S2);
    }

    private async Task<OptionChartResponse?> TryBuildOptionChartFromDhanAsync(
        LiveSymbol? symbol,
        string underlying,
        DateTime expiry,
        decimal strike,
        string side,
        string interval,
        CancellationToken ct)
    {
        if (_dhan is null || !_dhan.UseForDerivativesCharts
            || !_dhan.TryResolveOptionTradingSymbol(underlying, expiry, strike, side, out var fno, out var cacheKey))
        {
            return null;
        }

        await _dhan.RefreshMarketQuotesAsync([], [fno.TradingSymbol], ct);

        var underlyingLast = symbol?.Last ?? 0;
        if (underlyingLast <= 0 && _dhan.TryGetCachedQuote(underlying, out var spot) && spot.Last > 0)
        {
            underlyingLast = spot.Last;
        }

        decimal optionLast = 0;
        decimal open = 0;
        decimal close = 0;
        if (_dhan.TryGetCachedQuote(cacheKey, out var cached) && cached.Last > 0
            && OptionPremiumValidator.LooksLikeOptionPremium(cached.Last, underlyingLast))
        {
            optionLast = cached.Last;
            open = cached.Open;
            close = cached.Close;
        }

        var mapped = interval switch
        {
            "1m" or "minute" => "minute",
            "15m" or "15minute" => "15minute",
            "1h" or "60minute" => "60minute",
            "1D" or "day" => "day",
            _ => "5minute",
        };

        var ist = IndiaStandardTime.Zone;
        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var sessionEndLocal = nowIst.Date.AddHours(15).AddMinutes(30);
        var toIst = nowIst > new DateTimeOffset(
            DateTime.SpecifyKind(sessionEndLocal, DateTimeKind.Unspecified),
            ist.GetUtcOffset(sessionEndLocal))
            ? new DateTimeOffset(
                DateTime.SpecifyKind(sessionEndLocal, DateTimeKind.Unspecified),
                ist.GetUtcOffset(sessionEndLocal))
            : nowIst;
        var fromLocal = nowIst.Date.AddDays(-6).AddHours(9).AddMinutes(15);
        var fromIst = new DateTimeOffset(
            DateTime.SpecifyKind(fromLocal, DateTimeKind.Unspecified),
            ist.GetUtcOffset(fromLocal));

        IReadOnlyList<DayCandle> candles;
        try
        {
            candles = await _dhan.GetFnoCandlesAsync(fno, mapped, fromIst, toIst, ct);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Dhan option chart failed for {Symbol}", fno.TradingSymbol);
            candles = [];
        }

        if (candles.Count > 0 && optionLast <= 0)
        {
            var tail = candles[^1].Close;
            if (OptionPremiumValidator.LooksLikeOptionPremium(tail, underlyingLast))
            {
                optionLast = tail;
                open = candles[^1].Open;
                close = candles[^1].Close;
            }
        }

        if (optionLast <= 0 || !OptionPremiumValidator.LooksLikeOptionPremium(optionLast, underlyingLast))
        {
            return null;
        }

        var bars = ChartSessionMerger.ToBars(candles);
        var optionDhanFaithful = UseDhanChartData;
        bars = optionDhanFaithful
            ? SanitizeBars(bars, optionLast, mapped, dhanFaithful: true)
            : RoundChartBars(ChartBarSanitizer.SanitizeOptionBars(bars, mapped));
        // Strip broker phantom bars (identical OHLC forward-fills at session end).
        if (mapped != "day") bars = ChartSessionMerger.StripTrailingPhantomBars(bars);

        SymbolSnapshot snap;
        lock (_gate)
        {
            snap = symbol is not null ? ToSnapshot(symbol) : new SymbolSnapshot(
                underlying.ToUpperInvariant(),
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, "RANGE BOUND", false, 0);
        }

        var expiryLabel = expiry.ToString("dd MMM", CultureInfo.InvariantCulture).ToUpperInvariant();
        var right = side.Equals("PE", StringComparison.OrdinalIgnoreCase) ? "PE" : "CE";
        var name = $"{underlying.ToUpperInvariant()} {expiryLabel} {strike:0.##} {right}";
        if (bars.Count > 0 && optionDhanFaithful)
        {
            lock (_gate)
            {
                _optionDhanFormingTail[$"{name}|{mapped}"] = bars[^1];
            }
        }

        return new OptionChartResponse(
            name,
            fno.TradingSymbol,
            bars,
            optionLast,
            open,
            close,
            snap.B2,
            snap.B1,
            snap.S,
            snap.S1,
            snap.S2);
    }

    public async Task<IReadOnlyList<OptionChainItem>> OptionChainAsync(
        string underlying,
        DateTime expiry,
        CancellationToken ct)
    {
        var cacheKey = OptionChainCacheKey(underlying, expiry);
        if (_optionChainCache.TryGetValue(cacheKey, out var cached))
        {
            var age = DateTimeOffset.UtcNow - cached.SavedAt;
            var centred = OptionChainCentredOnSpot(underlying, cached.Chain);
            if (age < OptionChainFreshFor() && centred)
            {
                return cached.Chain;
            }

            // Stale-while-revalidate: an index switch must never wait on m.Stock when we have prices.
            if (age < OptionChainServeStaleFor() && cached.Chain.Count > 0 && centred)
            {
                _ = RefreshOptionChainAsync(underlying, expiry);
                return cached.Chain;
            }
        }

        return await RefreshOptionChainAsync(underlying, expiry).WaitAsync(ct);
    }

    /// <summary>Cached premium only (no broker call), for marking open option positions.</summary>
    public decimal? CachedOptionLast(string underlying, DateTime expiry, decimal strike, string side)
    {
        if (!_optionChainCache.TryGetValue(OptionChainCacheKey(underlying, expiry), out var cached))
        {
            return null;
        }

        var hit = cached.Chain.FirstOrDefault(q => q.Strike == strike && q.Side.Equals(side, StringComparison.OrdinalIgnoreCase));
        return hit is { Last: > 0 } ? hit.Last : null;
    }

    private static string OptionChainCacheKey(string underlying, DateTime expiry) =>
        $"{underlying.Trim().ToUpperInvariant()}:{expiry:yyyy-MM-dd}";

    private static TimeSpan OptionChainFreshFor() =>
        NseCashSession.IsLiveIntradayWindowNow() ? OptionChainLiveFreshFor : OptionChainClosedFreshFor;

    /// <summary>During market hours an old premium shown as current is worse than a short wait for m.Stock.</summary>
    private static TimeSpan OptionChainServeStaleFor() =>
        NseCashSession.IsLiveIntradayWindowNow() ? OptionChainLiveServeStaleFor : OptionChainClosedServeStaleFor;

    private static decimal OptionStrikeStep(string underlying) => underlying.ToUpperInvariant() switch
    {
        "BANKNIFTY" or "SENSEX" => 100m,
        "MIDCPNIFTY" => 25m,
        _ => 50m,
    };

    /// <summary>
    /// The cache key has no spot, so a window fetched from an early seed/unpriced spot (or before a big move)
    /// would otherwise keep being served around the wrong ATM.
    /// </summary>
    private bool OptionChainCentredOnSpot(string underlying, IReadOnlyList<OptionChainItem> chain)
    {
        if (chain.Count == 0)
        {
            return false;
        }

        decimal spot;
        lock (_gate)
        {
            var symbol = _symbols.FirstOrDefault(s => s.Name.Equals(underlying, StringComparison.OrdinalIgnoreCase));
            spot = symbol is null ? 0m : ToSnapshot(symbol).Last;
        }

        if (spot <= 0)
        {
            return true;
        }

        var step = OptionStrikeStep(underlying);
        var atm = Math.Round(spot / step, 0, MidpointRounding.AwayFromZero) * step;
        var centre = (chain.Min(q => q.Strike) + chain.Max(q => q.Strike)) / 2m;
        return Math.Abs(centre - atm) <= step * 2;
    }

    /// <summary>One m.Stock fetch per contract window at a time, shared by user requests and the warmer.</summary>
    private Task<IReadOnlyList<OptionChainItem>> RefreshOptionChainAsync(string underlying, DateTime expiry)
    {
        var cacheKey = OptionChainCacheKey(underlying, expiry);
        var lifetime = _historyCts?.Token ?? CancellationToken.None;
        var inflight = _optionChainInflight.GetOrAdd(
            cacheKey,
            key => new Lazy<Task<IReadOnlyList<OptionChainItem>>>(async () =>
            {
                try
                {
                    return await FetchOptionChainAsync(underlying, expiry, key, lifetime);
                }
                catch (Exception ex)
                {
                    if (ex is not OperationCanceledException)
                    {
                        _log.LogWarning(ex, "Option chain refresh failed for {Key}", key);
                    }

                    return _optionChainCache.TryGetValue(key, out var stale) ? stale.Chain : [];
                }
                finally
                {
                    _optionChainInflight.TryRemove(key, out _);
                }
            }));
        return inflight.Value;
    }

    /// <summary>Must match the frontend's default (first) expiry so warmed keys are the ones users request.</summary>
    private static DateTime NearestIndexOptionExpiry(string underlying)
    {
        var now = NseCashSession.IstNow();
        var from = now.Date;
        if (now.TimeOfDay >= new TimeSpan(15, 30, 0))
        {
            from = from.AddDays(1);
        }

        return IndexUniverse.NextOptionExpiryOnOrAfter(underlying, from);
    }

    /// <summary>
    /// Keeps every index's ATM±500 chain hot on the server (one shared m.Stock load for all users)
    /// so switching index tabs is served from cache instead of a cold 1–3 s broker fetch.
    /// </summary>
    private async Task WarmIndexOptionChainsLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var delay = TimeSpan.FromSeconds(5);
            if (MarketDataReady)
            {
                var live = NseCashSession.IsLiveIntradayWindowNow();
                // The index a user is watching is refreshed every few seconds by their own polls; the warmer
                // only keeps the others switch-ready, so it must never compete with them for m.Stock quota.
                var warmerFreshFor = live ? OptionChainWarmerLiveFreshFor : OptionChainClosedFreshFor;
                foreach (var index in IndexUniverse.IndexNames)
                {
                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    if (DateTimeOffset.UtcNow - MStockAuthClient.LastQuoteRateLimitedUtc < OptionChainWarmerRateLimitPause)
                    {
                        break;
                    }

                    var expiry = NearestIndexOptionExpiry(index);
                    if (_optionChainCache.TryGetValue(OptionChainCacheKey(index, expiry), out var cached)
                        && DateTimeOffset.UtcNow - cached.SavedAt < warmerFreshFor
                        && OptionChainCentredOnSpot(index, cached.Chain))
                    {
                        continue;
                    }

                    await RefreshOptionChainAsync(index, expiry);
                }

                delay = NseCashSession.IsLiveIntradayWindowNow()
                    ? TimeSpan.FromSeconds(2)
                    : TimeSpan.FromSeconds(30);
            }

            try
            {
                await Task.Delay(delay, ct);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task<IReadOnlyList<OptionChainItem>> FetchOptionChainAsync(
        string underlying,
        DateTime expiry,
        string cacheKey,
        CancellationToken ct)
    {
        LiveSymbol? symbol;
        lock (_gate)
        {
            symbol = _symbols.FirstOrDefault(s => s.Name.Equals(underlying, StringComparison.OrdinalIgnoreCase));
        }
        if (symbol is null || !MarketDataReady || expiry == default)
        {
            return [];
        }

        // Use the live board spot for ATM wings; only backfill when the symbol is still unpriced.
        // A blind OHLC refresh can regress Last and fetch the wrong strike window.
        var needsSpotRefresh = false;
        lock (_gate)
        {
            needsSpotRefresh = symbol.Last <= 0 || LooksLikeUnpricedSeed(symbol);
        }

        if (needsSpotRefresh)
        {
            try
            {
                var refreshed = await Broker.GetBoardQuoteAsync(underlying, ct);
                if (refreshed is { Last: > 0 })
                {
                    lock (_gate)
                    {
                        ApplyBrokerQuote(symbol, refreshed);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Option chain underlying quote refresh failed for {Name}", underlying);
            }
        }

        // Match the spot shown on the board (Dhan reference / session close), not a stale broker Last.
        decimal spot;
        lock (_gate)
        {
            spot = ToSnapshot(symbol).Last;
        }

        if (spot <= 0)
        {
            return [];
        }

        var step = OptionStrikeStep(underlying);
        var atm = Math.Round(spot / step, 0, MidpointRounding.AwayFromZero) * step;
        var wings = Math.Max(1, (int)Math.Ceiling(OptionChainSpotRadiusPoints / step));
        var requests = new List<OptionQuoteRequest>();
        for (var offset = -wings; offset <= wings; offset++)
        {
            var strike = atm + offset * step;
            if (strike <= 0)
            {
                continue;
            }
            requests.Add(new OptionQuoteRequest(underlying, expiry, strike, "CE"));
            requests.Add(new OptionQuoteRequest(underlying, expiry, strike, "PE"));
        }

        IReadOnlyList<OptionMarketQuote> quotes;
        try
        {
            using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            budget.CancelAfter(TimeSpan.FromSeconds(25));
            quotes = await Broker.GetOptionQuotesAsync(requests, budget.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            _log.LogWarning("Option chain quote fetch timed out for {Underlying} {Expiry:yyyy-MM-dd}", underlying, expiry);
            return [];
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Option chain quote fetch failed for {Underlying} {Expiry:yyyy-MM-dd}", underlying, expiry);
            return [];
        }

        var chain = quotes
            .Where(quote => OptionPremiumValidator.LooksLikeOptionPremium(quote.Last, spot))
            .Select(quote =>
            {
                var changePercent = quote.PreviousClose > 0
                    ? (quote.Last - quote.PreviousClose) / quote.PreviousClose * 100m
                    : 0m;
                return new OptionChainItem(
                    quote.Strike,
                    quote.Side,
                    quote.TradingSymbol,
                    quote.Last,
                    quote.Open,
                    quote.PreviousClose,
                    Math.Round(changePercent, 2),
                    quote.Bid,
                    quote.Ask,
                    quote.Volume,
                    quote.OpenInterest,
                    quote.Timestamp);
            })
            .OrderBy(quote => quote.Strike)
            .ThenBy(quote => quote.Side)
            .ToList();

        // A rate-limited batch drops whole strike pairs; keep their last known quote instead of blanking the row.
        if (chain.Count > 0
            && _optionChainCache.TryGetValue(cacheKey, out var previous)
            && previous.Chain.Count > 0)
        {
            var wanted = requests
                .Select(r => (r.Strike, Side: r.Side.ToUpperInvariant()))
                .ToHashSet();
            var have = chain
                .Select(q => (q.Strike, Side: q.Side.ToUpperInvariant()))
                .ToHashSet();
            var carried = previous.Chain
                .Where(q =>
                {
                    var key = (q.Strike, Side: q.Side.ToUpperInvariant());
                    return wanted.Contains(key) && !have.Contains(key);
                })
                .ToList();
            if (carried.Count > 0)
            {
                chain = chain
                    .Concat(carried)
                    .OrderBy(quote => quote.Strike)
                    .ThenBy(quote => quote.Side)
                    .ToList();
            }
        }

        if (chain.Count > 0)
        {
            _optionChainCache[cacheKey] = (DateTimeOffset.UtcNow, chain);
        }
        else if (_optionChainCache.TryGetValue(cacheKey, out var stale) && stale.Chain.Count > 0)
        {
            return stale.Chain;
        }

        return chain;
    }

    private static List<ChartBar> TrimPostMarketIntradayBars(IReadOnlyList<ChartBar> bars)
    {
        var ist = IndiaStandardTime.Zone;
        var sessionEndMinutes = 15 * 60 + 30;
        return bars
            .Where(b =>
            {
                var t = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), ist);
                var minutes = t.Hour * 60 + t.Minute;
                return minutes >= 9 * 60 + 15 && minutes < sessionEndMinutes;
            })
            .ToList();
    }

    private List<ChartBar> SanitizeBars(
        IReadOnlyList<ChartBar> bars,
        decimal last,
        string interval = "5minute",
        decimal sessionOpen = 0,
        bool dhanFaithful = false)
    {
        if (dhanFaithful)
        {
            var prepared = ChartDhanParity.PrepareDhanBars(
                bars,
                last,
                interval,
                patchFormingBar: NseCashSession.IsLiveIntradayWindowNow());
            AssertDhanHistoricalIntegrity(bars, prepared);
            return prepared;
        }

        return RoundChartBars(ChartBarSanitizer.SanitizeIntraday(bars, interval, last, sessionOpen));
    }

    private void AssertDhanHistoricalIntegrity(IReadOnlyList<ChartBar> before, IReadOnlyList<ChartBar> after)
    {
        if (!ChartDhanParity.AssertHistoricalBarsUnchanged(before, after, _log))
        {
            _log.LogError("Dhan chart pipeline altered closed candles — reverting to pre-patch historical.");
        }
    }

    private static List<ChartBar> RoundChartBars(IReadOnlyList<ChartBar> bars) =>
        bars.Select(static b => new ChartBar(
            b.Time,
            NiftyZoneFormula.RoundLine(b.Open),
            NiftyZoneFormula.RoundLine(b.High),
            NiftyZoneFormula.RoundLine(b.Low),
            NiftyZoneFormula.RoundLine(b.Close)))
            .ToList();

    private static List<ChartBar> ScaleChartBarsUniform(IReadOnlyList<ChartBar> bars, decimal ratio)
    {
        if (Math.Abs(ratio - 1m) < 0.0001m)
        {
            return bars.ToList();
        }

        return bars
            .Select(b => new ChartBar(
                b.Time,
                NiftyZoneFormula.RoundLine(b.Open * ratio),
                NiftyZoneFormula.RoundLine(b.High * ratio),
                NiftyZoneFormula.RoundLine(b.Low * ratio),
                NiftyZoneFormula.RoundLine(b.Close * ratio)))
            .ToList();
    }

    private static List<ChartBar> SyncTailBarToLive(IReadOnlyList<ChartBar> bars, decimal liveLast, string interval)
    {
        if (bars.Count == 0 || liveLast <= 0)
        {
            return bars.ToList();
        }

        var list = bars.ToList();
        var tail = list[^1];
        var patched = ChartBarSanitizer.ClampWicks(
            tail with
            {
                Close = liveLast,
                High = Math.Max(tail.High, liveLast),
                Low = Math.Min(tail.Low > 0 ? tail.Low : liveLast, liveLast),
            },
            interval);
        list[^1] = patched;
        return list;
    }

    private async Task<List<ChartBar>> MergeBrokerTodaySessionAsync(
        string symbolName,
        SymbolSnapshot snap,
        string mapped,
        string exchange,
        int token,
        List<ChartBar> bars,
        CancellationToken ct)
    {
        var nowIst = ChartSessionMerger.IstNow();
        var fromIst = ChartSessionMerger.SessionStartIst(nowIst.Date);
        IReadOnlyList<DayCandle> minuteToday = [];
        try
        {
            var toIst = ChartSessionMerger.SessionEndIst(nowIst.Date);
            minuteToday = await LoadSessionCandlesAsync(symbolName, exchange, token, "minute", fromIst, toIst, ct);
            if (minuteToday.Count == 0)
            {
                minuteToday = await LoadSessionCandlesAsync(symbolName, exchange, token, "1minute", fromIst, toIst, ct);
            }
        }
        catch (Exception exn)
        {
            _log.LogWarning(exn, "Today minute candles failed for {Name}", symbolName);
        }

        var todayInHistorical = CountTodayBars(bars);
        var todayBars = await ResolveTodayBarsAsync(symbolName, snap, mapped, exchange, token, minuteToday, ct);
        if (todayBars.Count == 0)
        {
            return bars;
        }

        if (todayBars.Count > todayInHistorical)
        {
            _log.LogInformation(
                "Chart {Name} {Interval} today merge: broker history had {Had} today bar(s), session load {Have}.",
                symbolName,
                mapped,
                todayInHistorical,
                todayBars.Count);
        }

        return ChartSessionMerger.MergeHistoricalWithToday(bars, todayBars);
    }

    private static int CountTodayBars(IReadOnlyList<ChartBar> bars)
    {
        var today = ChartSessionMerger.IstToday();
        var ist = IndiaStandardTime.Zone;
        return bars.Count(b => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), ist).Date == today);
    }

    private async Task<List<ChartBar>> ResolveTodayBarsAsync(
        string name,
        SymbolSnapshot snap,
        string mapped,
        string exchange,
        int token,
        IReadOnlyList<DayCandle> minuteToday,
        CancellationToken ct)
    {
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            _log.LogDebug(
                "Chart {Name} {Interval} ResolveTodayBarsAsync skipped — not in live intraday window (IST).",
                name,
                mapped);
            return [];
        }

        var nowIst = ChartSessionMerger.IstNow();
        var expected = ChartSessionMerger.MinExpectedTodayBars(nowIst, mapped);
        var canLoad = (_dhan?.CanLoadCharts(name) == true)
            || (Broker.HasSession && (token != 0 || IndexUniverse.IsIndex(name)));
        List<ChartBar> best = [];
        var bestScore = 0;

        void Consider(List<ChartBar> candidate, string source, int priority = 0)
        {
            if (candidate.Count == 0)
            {
                return;
            }

            var score = candidate.Count + priority;
            if (score > bestScore)
            {
                best = candidate;
                bestScore = score;
                _log.LogDebug(
                    "Chart {Name} {Interval} today candidate {Source}: {Count} bar(s).",
                    name,
                    mapped,
                    source,
                    candidate.Count);
            }
        }

        if (UseDhanChartData && _dhan?.CanLoadCharts(name) == true)
        {
            var anchor = ResolveChartPriceAnchor(name);
            try
            {
                var dhanToday = await SupplementDhanIntradayFromMinuteAsync(
                    name,
                    mapped,
                    anchor > 0 ? anchor : snap.Last,
                    nowIst,
                    ct);
                if (dhanToday.Count > 0)
                {
                    var dhanBars = BrokerQuoteGate.FilterBrokerIntradayBars(
                        ChartSessionMerger.ToBars(dhanToday),
                        mapped,
                        dhanFaithful: true);
                    dhanBars = SanitizeBars(
                        dhanBars,
                        anchor > 0 ? anchor : snap.Last,
                        mapped,
                        snap.TodayOpen,
                        dhanFaithful: true);
                    var dhanPriority = dhanBars.Count >= Math.Max(8, expected / 2) ? 1000 : 0;
                    Consider(dhanBars, "dhan-session", priority: dhanPriority);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Dhan today session load failed for {Name}", name);
            }
        }

        if (!UseDhanChartData)
        {
            if (canLoad)
            {
                Consider(await TryLoadIntradayApiTodayBarsAsync(exchange, token, mapped, ct), "intraday-api");
                Consider(await TryLoadTodaySessionBarsAsync(name, exchange, token, mapped, ct), "session-historical");
            }

            Consider(ChartSessionMerger.ResampleToday(minuteToday, mapped), "minute-range");

            if (canLoad && bestScore < expected)
            {
                try
                {
                    var fromIst = ChartSessionMerger.SessionStartIst(nowIst.Date);
                    var chunked = await HistoricalChartLoader.LoadChunkedForBoardAsync(
                        Broker,
                        name,
                        exchange,
                        token,
                        "minute",
                        fromIst,
                        nowIst,
                        1,
                        ct);
                    Consider(ChartSessionMerger.ResampleToday(chunked, mapped), "chunked-minute");
                }
                catch (Exception exn)
                {
                    _log.LogDebug(exn, "Chunked minute session failed for {Name}", name);
                }
            }

            if (canLoad && bestScore < expected)
            {
                try
                {
                    var intraday = await BrokerCandlesAsync(name, exchange, token, "minute", null, null, ct);
                    Consider(ChartSessionMerger.ResampleToday(intraday, mapped), "historical-minute");
                }
                catch (Exception exn)
                {
                    _log.LogDebug(exn, "Intraday candles failed for {Name}", name);
                }
            }
        }
        else if (bestScore == 0)
        {
            _log.LogWarning(
                "Chart {Name} {Interval}: Dhan today session produced no bars (UseDhanChartData).",
                name,
                mapped);
        }

        if (!UseDhanChartData)
        {
            List<IntradayTickBuilder.Tick> ticks;
            lock (_gate)
            {
                if (!_intradayTicks.TryGetValue(name, out ticks!))
                {
                    ticks = [];
                    _intradayTicks[name] = ticks;
                }
            }

            var stepMinutes = ChartSessionMerger.StepMinutes(mapped);
            if (bestScore < Math.Max(8, expected / 2)
                && ticks.Count < 12
                && snap.TodayOpen > 0
                && snap.Last > 0)
            {
                IntradayTickBuilder.BootstrapFromOpen(ticks, snap.TodayOpen, snap.Last, stepMinutes: stepMinutes);
            }

            var todayBars = IntradayTickBuilder.BuildBars(ticks, mapped, snap.TodayOpen);
            if (todayBars.Count > 0)
            {
                Consider(todayBars, "tick-ladder");
            }
        }

        if (best.Count > 0)
        {
            return best;
        }

        if (UseDhanChartData)
        {
            var cached = TryGetCachedDhanChartBars(name, mapped);
            if (cached is { Count: > 0 })
            {
                var todayOnly = FilterTodayChartBars(cached);
                if (todayOnly.Count > 0)
                {
                    return todayOnly;
                }
            }

            return [];
        }

        var syntheticToday = ChartSessionMerger.BuildCurrentBar(snap, mapped, snap.Last);
        if (syntheticToday.Count > 0)
        {
            _log.LogWarning("Chart {Name} {Interval} using current bar only; intraday history unavailable.", name, mapped);
        }

        return syntheticToday;
    }

    private List<ChartBar>? TryGetCachedDhanChartBars(string name, string mapped)
    {
        foreach (var depth in new[] { ChartLoadDepth.Full, ChartLoadDepth.Mid, ChartLoadDepth.Fast })
        {
            var key = ChartCacheKey(name, mapped, depth);
            if (_chartResponseCache.TryGetValue(key, out var warm)
                && warm.Chart.ChartSource == ChartSource.Dhan
                && warm.Chart.Candles.Count > 0)
            {
                return warm.Chart.Candles.ToList();
            }
        }

        return null;
    }

    private async Task<List<ChartBar>> TryLoadTodaySessionBarsAsync(
        string name,
        string exchange,
        int token,
        string mapped,
        CancellationToken ct)
    {
        var nowIst = ChartSessionMerger.IstNow();
        var fromIst = ChartSessionMerger.SessionStartIst(nowIst.Date);
        var toIst = ChartSessionMerger.IsCashSessionOpen(nowIst)
            ? nowIst
            : ChartSessionMerger.SessionEndIst(nowIst.Date);

        var expected = ChartSessionMerger.MinExpectedTodayBars(nowIst, mapped);
        List<ChartBar>? best = null;
        foreach (var alt in new[] { "minute", "1minute", mapped, "5minute" })
        {
            if (string.IsNullOrWhiteSpace(alt))
            {
                continue;
            }

            try
            {
                var raw = await LoadSessionCandlesAsync(name, exchange, token, alt, fromIst, toIst, ct);
                if (raw.Count == 0)
                {
                    continue;
                }

                var bars = string.Equals(alt, mapped, StringComparison.OrdinalIgnoreCase)
                    ? ChartSessionMerger.ToBars(raw)
                    : ChartSessionMerger.ResampleToday(raw, mapped);
                if (bars.Count == 0)
                {
                    continue;
                }

                if (best is null || bars.Count > best.Count)
                {
                    best = bars;
                }

                if (best.Count >= expected)
                {
                    break;
                }
            }
            catch (Exception exn)
            {
                _log.LogDebug(exn, "Session {Alt} candles failed for {Name}", alt, name);
            }
        }

        if (best is { Count: > 0 })
        {
            _log.LogInformation(
                "Chart {Name} {Interval} session load: {Count} today bar(s) (expected ~{Expected}).",
                name,
                mapped,
                best.Count,
                expected);
        }

        return best ?? [];
    }

    private async Task<List<ChartBar>> TryLoadIntradayApiTodayBarsAsync(
        string exchange,
        int token,
        string mapped,
        CancellationToken ct)
    {
        if (!Broker.HasSession)
        {
            return [];
        }

        List<ChartBar>? best = null;
        foreach (var alt in new[] { "minute", mapped, "5minute" })
        {
            if (string.IsNullOrWhiteSpace(alt))
            {
                continue;
            }

            try
            {
                var raw = await Broker.GetIntradayCandlesAsync(exchange, token, alt, ct);
                if (raw.Count == 0)
                {
                    continue;
                }

                var bars = string.Equals(alt, mapped, StringComparison.OrdinalIgnoreCase)
                    ? FilterTodayChartBars(ChartSessionMerger.ToBars(raw))
                    : ChartSessionMerger.ResampleToday(raw, mapped);
                if (bars.Count == 0)
                {
                    continue;
                }

                if (best is null || bars.Count > best.Count)
                {
                    best = bars;
                }
            }
            catch (Exception exn)
            {
                _log.LogDebug(exn, "Intraday API {Alt} failed for token {Token}", alt, token);
            }
        }

        return best ?? [];
    }

    private static List<ChartBar> FilterTodayChartBars(IReadOnlyList<ChartBar> bars)
    {
        var today = ChartSessionMerger.IstToday();
        var ist = IndiaStandardTime.Zone;
        return bars
            .Where(b => TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), ist).Date == today)
            .ToList();
    }

    private async Task PublishChartLiveAsync(string name)
    {
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            return;
        }

        LiveSymbol symbol;
        lock (_gate)
        {
            symbol = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))!;
            if (symbol is null || symbol.Last <= 0)
            {
                return;
            }
        }

        var intervals = ChartLiveStreamService.WatchedIntervals(name);
        if (intervals.Count == 0)
        {
            return;
        }

        var snap = ToSnapshot(symbol);
        if (UseDhanChartData && _dhan?.CanLoadCharts(name) == true)
        {
            foreach (var interval in intervals)
            {
                ChartBar? tail = null;
                foreach (var depth in new[] { ChartLoadDepth.Fast, ChartLoadDepth.Mid, ChartLoadDepth.Full })
                {
                    var key = ChartCacheKey(name, interval, depth);
                    if (_chartResponseCache.TryGetValue(key, out var warm)
                        && warm.Chart.ChartSource == ChartSource.Dhan
                        && warm.Chart.Candles.Count > 0)
                    {
                        tail = warm.Chart.Candles[^1];
                        break;
                    }
                }

                tail ??= _chartResponseCache.Values
                    .Select(v => v.Chart)
                    .FirstOrDefault(c =>
                        c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                        && c.ChartSource == ChartSource.Dhan
                        && c.Candles.Count > 0)
                    ?.Candles[^1];

                if (tail is null)
                {
                    continue;
                }

                // Check if the cached tail candle is from the CURRENT 5m/15m/1h window.
                // If the window has advanced (e.g. tail=09:35, now=09:41 → window=09:40),
                // patching tail.Time would keep sending the stale 09:35 candle — the chart
                // would never show the new 09:40 bar.  Synthesize the current window instead.
                var step           = ChartSessionMerger.StepMinutes(interval);
                var currentBucket  = ChartSessionMerger.BucketStartIst(ChartSessionMerger.IstNow(), step)
                                         .ToUnixTimeSeconds();
                ChartBar formingBar;
                if (tail.Time >= currentBucket)
                {
                    // Tail is in the current window — patch its close/high/low with live LTP.
                    formingBar = ChartDhanParity.PatchFormingBarFromLtp(tail, snap.Last, _log);
                }
                else
                {
                    // Tail is a completed past candle — synthesize the new forming bar.
                    var synthetic = ChartSessionMerger.BuildCurrentBar(snap, interval, snap.Last);
                    if (synthetic.Count == 0)
                    {
                        continue;
                    }
                    formingBar = synthetic[0];
                }

                if (!IntradayBarGuard.TryValidateLiveBar(formingBar, _log, "PublishChartLiveAsync", snap.Name))
                {
                    continue;
                }

                await _chartLiveStream.PublishAsync(
                    new ChartLiveUpdate(
                        snap.Name,
                        interval,
                        formingBar,
                        snap.Last,
                        snap.B2,
                        snap.B1,
                        snap.S,
                        snap.S1,
                        snap.S2,
                        DateTimeOffset.UtcNow,
                        ChartSource.Dhan,
                        FormingPatchOnly: true));
            }

            return;
        }

        List<IntradayTickBuilder.Tick> ticks;
        lock (_gate)
        {
            if (!_intradayTicks.TryGetValue(name, out ticks!) || ticks.Count == 0)
            {
                return;
            }
        }

        var todayOpen = symbol.TodayOpen;
        foreach (var interval in intervals)
        {
            var bars = IntradayTickBuilder.BuildBars(ticks, interval, todayOpen);
            if (bars.Count == 0)
            {
                continue;
            }

            var bar = bars[^1];
            if (!IntradayBarGuard.TryValidateLiveBar(bar, _log, "PublishChartLiveAsync/ticks", snap.Name))
            {
                continue;
            }

            await _chartLiveStream.PublishAsync(
                new ChartLiveUpdate(
                    snap.Name,
                    interval,
                    bar,
                    snap.Last,
                    snap.B2,
                    snap.B1,
                    snap.S,
                    snap.S1,
                    snap.S2,
                    DateTimeOffset.UtcNow,
                    ChartSource.MStock));
        }
    }

    private LiveSymbol? ResolveSymbolForWebSocketTick(MStockWebSocketTick tick)
    {
        if (IndexUniverse.TryResolveBoardByInstrumentToken(tick.InstrumentToken, tick.Exchange, out var indexName))
        {
            return _symbols.FirstOrDefault(s => s.Name.Equals(indexName, StringComparison.OrdinalIgnoreCase));
        }

        return _symbols.FirstOrDefault(s => s.InstrumentToken == tick.InstrumentToken && tick.InstrumentToken > 0);
    }

    private void RecordIntradayTick(string name, decimal last, decimal todayOpen)
    {
        if (last <= 0)
        {
            return;
        }

        var isMcx = CommodityUniverse.IsCommodity(name);
        if (isMcx)
        {
            if (!McxTradingSession.IsLiveIntradayWindowNow())
            {
                return;
            }
        }
        else
        {
            if (!ChartSessionMerger.IsCashSessionOpen(ChartSessionMerger.IstNow()))
            {
                return;
            }
        }

        lock (_gate)
        {
            if (!_intradayTicks.TryGetValue(name, out var ticks))
            {
                ticks = [];
                _intradayTicks[name] = ticks;
            }

            if (isMcx)
            {
                IntradayTickBuilder.RecordMcx(ticks, last);
            }
            else
            {
                if (!UseDhanChartData && ticks.Count == 0 && todayOpen > 0 && last > 0)
                {
                    IntradayTickBuilder.BootstrapFromOpen(ticks, todayOpen, last);
                }

                IntradayTickBuilder.Record(ticks, last);
            }
        }
    }

    private void ScheduleIndexChartWarmup()
    {
        if (Interlocked.CompareExchange(ref _chartWarmupScheduled, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(2));
                if (_dhan?.IsChartsRateLimited() == true)
                {
                    return;
                }

                await ChartAsync("NIFTY", "5minute", CancellationToken.None, ChartLoadDepth.Mid);
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Chart warmup failed for NIFTY");
            }
        });
    }

    private static List<DayCandle> DayCandlesFromBars(IReadOnlyList<ChartBar> bars)
    {
        var ist = IndiaStandardTime.Zone;
        return bars
            .Select(b => new DayCandle(
                TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(b.Time), ist),
                b.Open,
                b.High,
                b.Low,
                b.Close))
            .ToList();
    }

    private static List<DayCandle> MergeDayCandles(IReadOnlyList<DayCandle> left, IReadOnlyList<DayCandle> right)
    {
        var map = new SortedDictionary<long, DayCandle>();
        foreach (var candle in left.Concat(right))
        {
            map[candle.Time.ToUnixTimeSeconds()] = candle;
        }

        return map.Values.ToList();
    }

    private decimal ResolveTodayOpenForChart(string boardName)
    {
        lock (_gate)
        {
            var sym = _symbols.FirstOrDefault(s => s.Name.Equals(boardName, StringComparison.OrdinalIgnoreCase));
            return sym?.TodayOpen ?? 0;
        }
    }

    private static int MinDhanIntradayBars(ChartLoadDepth depth, string mapped, DateTimeOffset nowIst)
    {
        if (mapped == "day")
        {
            return depth == ChartLoadDepth.Fast ? 10 : 30;
        }

        var todayExpected = ChartSessionMerger.MinExpectedTodayBars(nowIst, mapped);
        return depth switch
        {
            ChartLoadDepth.Fast => Math.Max(8, todayExpected),
            ChartLoadDepth.Mid => Math.Max(24, todayExpected * 3),
            _ => Math.Max(40, todayExpected * 6),
        };
    }

    private List<DayCandle> SanitizeDhanIntradayCandles(
        IReadOnlyList<DayCandle> candles,
        string boardName,
        string mapped,
        decimal anchor)
    {
        if (candles.Count == 0)
        {
            return [];
        }

        if (_dhan?.PreferDhanForDisplay == true)
        {
            return candles
                .Where(c => c.Open > 0 && c.Close > 0 && c.High >= c.Low)
                .OrderBy(c => c.Time)
                .ToList();
        }

        if (mapped != "day" && candles.Count >= 8 && DhanIndexMap.IsSupportedIndex(boardName))
        {
            return candles
                .Where(c => c.Open > 0 && c.Close > 0 && c.High >= c.Low)
                .OrderBy(c => c.Time)
                .ToList();
        }

        if (mapped == "day")
        {
            var daily = anchor > 0
                ? ChartBarSanitizer.TryRescaleUniformDrift(candles, anchor)
                : candles.ToList();
            return anchor > 0
                ? ChartBarSanitizer.FilterDayCandlesToLiveAnchor(daily, anchor)
                : daily;
        }

        var rescaled = anchor > 0
            ? ChartBarSanitizer.TryRescaleUniformDrift(candles, anchor)
            : candles.ToList();
        var bars = ChartSessionMerger.ToBars(rescaled);
        if (DhanIndexMap.IsSupportedIndex(boardName) && bars.Count >= 8)
        {
            bars = ChartBarSanitizer.FixSessionOpenSpikeBars(
                bars,
                anchor,
                ResolveTodayOpenForChart(boardName),
                mapped);
            return DayCandlesFromBars(bars);
        }

        if (anchor > 0)
        {
            bars = ChartBarSanitizer.TryRescaleUniformDrift(bars, anchor);
            bars = ChartBarSanitizer.TrimIntradayHistoryToLiveAnchor(bars, anchor);
            bars = ChartBarSanitizer.FixSessionOpenSpikeBars(
                bars,
                anchor,
                ResolveTodayOpenForChart(boardName),
                mapped);
        }

        return DayCandlesFromBars(bars);
    }

    private async Task<List<DayCandle>> SupplementDhanIntradayFromMinuteAsync(
        string name,
        string mapped,
        decimal anchor,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        if (_dhan?.CanLoadCharts(name) != true || mapped == "day")
        {
            return [];
        }

        var sessionFrom = ChartSessionMerger.SessionStartIst(ChartSessionMerger.IstNow().Date);
        var minute = await _dhan.GetBoardCandlesAsync(name, "minute", sessionFrom, toIst, ct);
        if (minute.Count == 0 && mapped != "minute")
        {
            minute = await _dhan.GetBoardCandlesAsync(name, mapped, sessionFrom, toIst, ct);
        }

        if (minute.Count == 0)
        {
            return [];
        }

        if (mapped == "minute")
        {
            return minute.ToList();
        }

        return DayCandlesFromBars(ChartSessionMerger.ResampleToday(minute, mapped));
    }

    private async Task<(IReadOnlyList<DayCandle> Candles, string Exchange, bool FromDhan, bool DhanResampled)>
        LoadBrokerIntradayCandlesAsync(
        string name,
        string mapped,
        IReadOnlyList<string> exchanges,
        int token,
        ChartLoadDepth depth,
        CancellationToken ct)
    {
        var useDhanCharts = _dhan?.CanLoadCharts(name) == true;
        var dhanOnly = _dhan?.PreferDhanForDisplay == true && _dhan.IsActive;
        if (!useDhanCharts && (!Broker.HasSession || (token == 0 && !IndexUniverse.IsIndex(name))))
        {
            return ([], exchanges.FirstOrDefault() ?? "NSE", false, false);
        }

        var ist = IndiaStandardTime.Zone;
        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var lastSession = NseCashSession.LastTradedSessionDate();
        var lastSessionDate = lastSession.ToDateTime(TimeOnly.MinValue);
        DateTimeOffset toIst;
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            toIst = ChartSessionMerger.SessionEndIst(lastSessionDate);
        }
        else
        {
            var sessionEndLocal = nowIst.Date.AddHours(15).AddMinutes(30);
            toIst = nowIst > new DateTimeOffset(
                DateTime.SpecifyKind(sessionEndLocal, DateTimeKind.Unspecified),
                ist.GetUtcOffset(sessionEndLocal))
                ? new DateTimeOffset(
                    DateTime.SpecifyKind(sessionEndLocal, DateTimeKind.Unspecified),
                    ist.GetUtcOffset(sessionEndLocal))
                : nowIst;
        }

        // Fast depth = latest 2 sessions only (1 historical + today) → near-instant first paint.
        // Mid  depth = ~5 sessions  → progressive stage 2, fills in prior week.
        // Full depth = full history (up to ~12 sessions for 5m) → background deep history.
        var lookbackDays = depth switch
        {
            ChartLoadDepth.Fast => mapped switch
            {
                "minute"    => 1,
                "5minute"   => 2,
                "15minute"  => 2,
                "60minute"  => 4,
                "day"       => 60,
                _           => 2,
            },
            ChartLoadDepth.Mid => mapped switch
            {
                "minute"    => 2,
                "5minute"   => 6,
                "15minute"  => 6,
                "60minute"  => 10,
                "day"       => 90,
                _           => 6,
            },
            _ => mapped switch          // Full
            {
                "minute"    => 2,
                "5minute"   => 12,
                "15minute"  => 12,
                "60minute"  => 21,
                "day"       => 120,
                _           => 12,
            },
        };
        var historyAnchorDate = NseCashSession.IsLiveIntradayWindowNow() ? nowIst.Date : lastSessionDate;
        var fromLocal = historyAnchorDate.AddDays(-lookbackDays).AddHours(9).AddMinutes(15);
        var fromIst = new DateTimeOffset(
            DateTime.SpecifyKind(fromLocal, DateTimeKind.Unspecified),
            ist.GetUtcOffset(fromLocal));

        // Fast: single chunk. Mid: 2 chunks max. Full: 4-day chunks (unchanged).
        var chunkDays = depth switch
        {
            ChartLoadDepth.Fast => lookbackDays,
            ChartLoadDepth.Mid  => 4,
            _                   => mapped is "minute" ? 1 : 4,
        };
        if (_dhan?.CanLoadCharts(name) == true)
        {
            try
            {
                // Note: NSE/BSE index intraday calls bypass the shared equity rate-limit in
                // DhanReferenceFeed.GetIntradayCandlesAsync — no early-return needed here.
                // (Equity warm-up 429s must not block index today-session data.)

                var anchor = ResolveChartPriceAnchor(name);
                var dhanResampled = false;
                IReadOnlyList<DayCandle> dhanBars;
                if (mapped != "day")
                {
                    IReadOnlyList<DayCandle> history;
                    if (IndexUniverse.IsIndex(name))
                    {
                        var fastFromDate = NseCashSession.IsLiveIntradayWindowNow() ? nowIst.Date : lastSessionDate;
                        var loadFrom = depth == ChartLoadDepth.Fast
                            ? ChartSessionMerger.SessionStartIst(fastFromDate)
                            : fromIst;
                        history = await _dhan.GetBoardCandlesAsync(name, mapped, loadFrom, toIst, ct);
                    }
                    else
                    {
                        var equitySessionDay = NseCashSession.IsLiveIntradayWindowNow()
                            ? nowIst.Date
                            : lastSessionDate;
                        var sessionFrom = ChartSessionMerger.SessionStartIst(equitySessionDay);
                        var todaySession = await _dhan.GetBoardCandlesAsync(name, mapped, sessionFrom, toIst, ct);
                        var historyFrom = depth == ChartLoadDepth.Fast ? sessionFrom : fromIst;
                        history = todaySession.Count >= MinDhanIntradayBars(depth, mapped, nowIst)
                            ? todaySession
                            : await _dhan.GetBoardCandlesAsync(name, mapped, historyFrom, toIst, ct);
                        if (history.Count > 0 && todaySession.Count > 0 && depth != ChartLoadDepth.Fast)
                        {
                            history = MergeDayCandles(history, todaySession);
                        }
                    }

                    IReadOnlyList<DayCandle> todayMinute = [];
                    if (!IndexUniverse.IsIndex(name) && history.Count < MinDhanIntradayBars(depth, mapped, nowIst))
                    {
                        todayMinute = await SupplementDhanIntradayFromMinuteAsync(name, mapped, anchor, toIst, ct);
                    }

                    if (!IndexUniverse.IsIndex(name) && history.Count < MinDhanIntradayBars(depth, mapped, nowIst))
                    {
                        var minuteHistory = await _dhan.GetBoardCandlesAsync(name, "minute", fromIst, toIst, ct);
                        if (minuteHistory.Count > history.Count)
                        {
                            if (mapped == "minute")
                            {
                                history = minuteHistory;
                            }
                            else
                            {
                                var resampled = ChartSessionMerger.ResampleBars(
                                    ChartSessionMerger.ToBars(minuteHistory),
                                    mapped);
                                history = DayCandlesFromBars(resampled);
                                dhanResampled = true;
                            }

                            _log.LogInformation(
                                "Chart {Name} {Interval} resampled from Dhan 1m ({Minute} rows → {Out} bars).",
                                name,
                                mapped,
                                minuteHistory.Count,
                                history.Count);
                        }
                    }

                    if (todayMinute.Count > 0 && mapped != "minute")
                    {
                        dhanResampled = true;
                    }

                    dhanBars = todayMinute.Count > 0
                        ? MergeDayCandles(history, todayMinute)
                        : history;
                }
                else
                {
                    dhanBars = await _dhan.GetBoardCandlesAsync(name, mapped, fromIst, toIst, ct);
                }

                if (dhanBars.Count > 0)
                {
                    var scaled = SanitizeDhanIntradayCandles(dhanBars, name, mapped, anchor);
                    if (scaled.Count == 0)
                    {
                        scaled = dhanBars
                            .Where(c => c.Open > 0 && c.Close > 0 && c.High >= c.Low)
                            .OrderBy(c => c.Time)
                            .ToList();
                    }

                    var target = MinDhanIntradayBars(depth, mapped, nowIst);
                    if (mapped != "day" && scaled.Count < target && scaled.Count < 8)
                    {
                        var extra = await SupplementDhanIntradayFromMinuteAsync(name, mapped, anchor, toIst, ct);
                        if (extra.Count > scaled.Count)
                        {
                            if (mapped != "minute")
                            {
                                dhanResampled = true;
                            }

                            scaled = SanitizeDhanIntradayCandles(MergeDayCandles(scaled, extra), name, mapped, anchor);
                        }
                    }

                    if (scaled.Count > 0)
                    {
                        var segment = DhanIndexMap.IsSupportedIndex(name) ? DhanIndexMap.Segment : "NSE_EQ";

                        // For Dhan-supported indices (e.g. SENSEX) that return only today's
                        // session in the intraday API, supplement with synthesized historical
                        // bars from daily candles so the chart shows multi-day context.
                        if (DhanIndexMap.IsSupportedIndex(name)
                            && mapped != "day"
                            && depth != ChartLoadDepth.Fast)
                        {
                            try
                            {
                                var ist2 = IndiaStandardTime.Zone;
                                var todayDate = DateOnly.FromDateTime(
                                    TimeZoneInfo.ConvertTime(nowIst, ist2).Date);
                                var distinctDays = scaled
                                    .Select(c => DateOnly.FromDateTime(
                                        TimeZoneInfo.ConvertTime(c.Time, ist2).Date))
                                    .Distinct()
                                    .Count(d => NseCashSession.IsTradingDay(d));
                                _log.LogDebug("SYNTH_DEBUG {Name} {Interval}: scaledBars={S} distinctTradingDays={D} todayDate={T} depth={Depth}",
                                    name, mapped, scaled.Count, distinctDays, todayDate, depth);
                                if (distinctDays <= 1)
                                {
                                    // Only today — supplement historical context from daily API
                                    var daily = await _dhan.GetBoardCandlesAsync(
                                        name, "day", fromIst, toIst, ct);
                                    _log.LogDebug("SYNTH_DEBUG {Name}: daily.Count={DC} priorCutoff={T}",
                                        name, daily.Count, todayDate);
                                    if (daily.Count >= 2)
                                    {
                                        // Only synthesize for completed (pre-today) sessions
                                        var priorDaily = daily
                                            .Where(c => DateOnly.FromDateTime(
                                                TimeZoneInfo.ConvertTime(c.Time, ist2).Date) < todayDate)
                                            .ToList();
                                        _log.LogDebug("SYNTH_DEBUG {Name}: priorDaily.Count={P}",
                                            name, priorDaily.Count);
                                        if (priorDaily.Count >= 1)
                                        {
                                            var synth = SynthesizeIntradayFromDailyCandles(
                                                priorDaily, mapped, name, anchor, nowIst);
                                            _log.LogDebug("SYNTH_DEBUG {Name}: synth.Count={SC}",
                                                name, synth.Count);
                                            if (synth.Count >= 8)
                                            {
                                                var combined = MergeDayCandles(synth, scaled);
                                                _log.LogInformation(
                                                    "Chart {Name} {Interval}: merged {SynthBars} synthetic " +
                                                    "historical bars + {TodayBars} today bars → {Total} total.",
                                                    name, mapped, synth.Count, scaled.Count, combined.Count);
                                                scaled = SanitizeDhanIntradayCandles(
                                                    combined, name, mapped, anchor);
                                                dhanResampled = true;
                                            }
                                        }
                                    }
                                }
                            }
                            catch (Exception synthEx)
                            {
                                _log.LogWarning(synthEx,
                                    "Historical synthesis supplement FAILED for {Name}", name);
                            }
                        }

                        _log.LogInformation(
                            "Chart {Name} {Interval} from Dhan ({Bars} bars, raw={Raw}, target={Target}, anchor={Anchor:0.##})",
                            name,
                            mapped,
                            scaled.Count,
                            dhanBars.Count,
                            target,
                            anchor);
                        return (scaled, segment, !dhanResampled, dhanResampled);
                    }

                    _log.LogWarning(
                        "Dhan chart {Name} {Interval}: {Raw} raw candles unusable after sanitize (anchor {Anchor:0.##})",
                        name,
                        mapped,
                        dhanBars.Count,
                        anchor);
                }

                // Fallback: Dhan intraday returned completely empty — synthesize from daily.
                if (dhanBars.Count == 0
                    && DhanIndexMap.IsSupportedIndex(name)
                    && mapped != "day"
                    && depth != ChartLoadDepth.Fast)
                {
                    try
                    {
                        var daily = await _dhan.GetBoardCandlesAsync(name, "day", fromIst, toIst, ct);
                        if (daily.Count >= 2)
                        {
                            var synth = SynthesizeIntradayFromDailyCandles(daily, mapped, name, anchor, nowIst);
                            if (synth.Count >= 8)
                            {
                                _log.LogInformation(
                                    "Chart {Name} {Interval}: {Bars} bars synthesized from {Days} daily candles " +
                                    "(Dhan intraday API returned empty).",
                                    name, mapped, synth.Count, daily.Count);
                                return (synth, DhanIndexMap.Segment, false, true);
                            }
                        }
                    }
                    catch (Exception synthEx)
                    {
                        _log.LogDebug(synthEx, "Daily-candle fallback synthesis failed for {Name}", name);
                    }
                }
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Dhan chart load failed for {Name} {Interval}", name, mapped);
            }
        }

        if (dhanOnly && useDhanCharts)
        {
            if (IndexUniverse.IsIndex(name) && mapped != "day")
            {
                var seeded = TrySeedIndexChartFromLocalCache(name, mapped, depth, fromIst, toIst);
                if (seeded.Count >= 8)
                {
                    var anchorSeed = ResolveChartPriceAnchor(name);
                    var scaledSeed = SanitizeDhanIntradayCandles(seeded, name, mapped, anchorSeed);
                    if (scaledSeed.Count >= 8)
                    {
                        _log.LogInformation(
                            "Chart {Name} {Interval}: {Bars} bars from local cache (Dhan empty, market closed or rate-limited).",
                            name,
                            mapped,
                            scaledSeed.Count);
                        return (scaledSeed, DhanIndexMap.Segment, true, false);
                    }
                }
            }

            return ([], exchanges.FirstOrDefault() ?? "NSE", false, false);
        }

        foreach (var ex in exchanges)
        {
            try
            {
                if (mapped == "day")
                {
                    var day = await BrokerCandlesAsync(name, ex, token, mapped, null, null, ct);
                    if (day.Count > 0)
                    {
                        return (day, ex, false, false);
                    }

                    continue;
                }

                if (depth == ChartLoadDepth.Fast)
                {
                    // Priority 1: broker intraday endpoint (today only, fastest).
                    try
                    {
                        var intradayFast = await Broker.GetIntradayCandlesAsync(ex, token, mapped, ct);
                        if (intradayFast.Count >= 8)
                        {
                            return (intradayFast, ex, false, false);
                        }
                    }
                    catch (Exception exFast)
                    {
                        _log.LogDebug(exFast, "Fast intraday chart failed for {Name} {Exchange} {Interval}", name, ex, mapped);
                    }

                    // Priority 2: today date-range from broker historical API.
                    var todayFrom = new DateTimeOffset(
                        DateTime.SpecifyKind(nowIst.Date.AddHours(9).AddMinutes(15), DateTimeKind.Unspecified),
                        ist.GetUtcOffset(nowIst.Date.AddHours(9).AddMinutes(15)));
                    var todayOnly = await Broker.GetCandlesAsync(ex, token, mapped, todayFrom, toIst, ct);
                    if (todayOnly.Count >= 8)
                    {
                        return (todayOnly, ex, false, false);
                    }

                    // Priority 3: 1 prior session + today (single-chunk historical call).
                    var priorFrom = new DateTimeOffset(
                        DateTime.SpecifyKind(nowIst.Date.AddDays(-2).AddHours(9).AddMinutes(15), DateTimeKind.Unspecified),
                        ist.GetUtcOffset(nowIst.Date.AddDays(-2).AddHours(9).AddMinutes(15)));
                    var shortHistory = await Broker.GetCandlesAsync(ex, token, mapped, priorFrom, toIst, ct);
                    if (shortHistory.Count > 0)
                    {
                        return (shortHistory, ex, false, false);
                    }

                    continue;
                }

                // Broker "intraday" endpoint is today-only; use it only for 1-day lookback (1m).
                if (mapped != "day" && lookbackDays <= 1)
                {
                    var fastInterval = mapped;
                    try
                    {
                        var intraday = await Broker.GetIntradayCandlesAsync(ex, token, fastInterval, ct);
                        if (intraday.Count >= 12)
                        {
                            return (intraday, ex, false, false);
                        }
                    }
                    catch (Exception exFast)
                    {
                        _log.LogDebug(exFast, "Fast intraday chart failed for {Name} {Exchange} {Interval}", name, ex, fastInterval);
                    }
                }

                var attempt = await HistoricalChartLoader.LoadChunkedForBoardAsync(
                    Broker,
                    name,
                    ex,
                    token,
                    mapped,
                    fromIst,
                    toIst,
                    chunkDays,
                    ct);
                if (attempt.Count > 0)
                {
                    var anchor = ResolveChartPriceAnchor(name);
                    if (anchor > 0)
                    {
                        attempt = ChartBarSanitizer.TryRescaleUniformDrift(attempt, anchor);
                        attempt = ChartBarSanitizer.FilterDayCandlesToLiveAnchor(attempt, anchor);
                    }

                    if (attempt.Count > 0)
                    {
                        return (attempt, ex, false, false);
                    }
                }
            }
            catch (Exception exn)
            {
                _log.LogWarning(exn, "Chart candles failed for {Name} {Exchange} {Interval}", name, ex, mapped);
            }
        }

        return ([], exchanges.FirstOrDefault() ?? "NSE", false, false);
    }

    private static int SyntheticTradingDayCount(string mapped, ChartLoadDepth depth) =>
        depth switch
        {
            ChartLoadDepth.Fast => mapped switch
            {
                "minute" => 1,
                "5minute" => 2,
                "15minute" => 2,
                "60minute" => 4,
                "day" => 60,
                _ => 2,
            },
            ChartLoadDepth.Mid => mapped switch
            {
                "minute" => 2,
                "5minute" => 6,
                "15minute" => 6,
                "60minute" => 10,
                "day" => 90,
                _ => 6,
            },
            _ => mapped switch
            {
                "minute" => 2,
                "5minute" => 12,
                "15minute" => 12,
                "60minute" => 21,
                "day" => 120,
                _ => 12,
            },
        };

    private static List<DateOnly> CollectRecentTradingDays(int count)
    {
        var list = new List<DateOnly>();
        var cursor = NseCashSession.IstToday();
        while (list.Count < count)
        {
            if (NseCashSession.IsTradingDay(cursor))
            {
                list.Add(cursor);
            }

            cursor = cursor.AddDays(-1);
        }

        return list;
    }

    private static List<ChartBar> BuildSyntheticIntraday(SymbolSnapshot snap, string interval, ChartLoadDepth depth = ChartLoadDepth.Full)
    {
        var stepMinutes = interval switch
        {
            "minute" => 1,
            "15minute" => 15,
            "60minute" => 60,
            "day" => 1440,
            _ => 5,
        };

        var ist = IndiaStandardTime.Zone;
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var anchorPrice = snap.TodayOpen > 0 ? snap.TodayOpen : snap.Last > 0 ? snap.Last : 100m;
        var tick = Math.Max(0.05m, anchorPrice * 0.00035m);
        var tradingDays = CollectRecentTradingDays(SyntheticTradingDayCount(interval, depth));
        tradingDays.Sort();

        if (interval == "day")
        {
            var bars = new List<ChartBar>();
            var price = anchorPrice;
            foreach (var day in tradingDays)
            {
                var rng = new Random(HashCode.Combine(snap.Name, "day", day));
                var open = price;
                var move = ((decimal)rng.NextDouble() * 2m - 1m) * tick * 8m;
                var close = Math.Clamp(open + move, snap.S2 > 0 ? snap.S2 * 0.99m : open * 0.98m, snap.B2 > 0 ? snap.B2 * 1.01m : open * 1.02m);
                var high = Math.Max(open, close) + tick * 2m;
                var low = Math.Min(open, close) - tick * 2m;
                var sessionOpen = new DateTime(day.Year, day.Month, day.Day, 9, 15, 0, DateTimeKind.Unspecified);
                var utc = new DateTimeOffset(sessionOpen, ist.GetUtcOffset(sessionOpen));
                bars.Add(new ChartBar(utc.ToUnixTimeSeconds(), open, high, low, close));
                price = close;
            }

            if (bars.Count > 0 && snap.Last > 0)
            {
                var last = bars[^1] with
                {
                    Close = snap.Last,
                    High = Math.Max(bars[^1].High, snap.Last),
                    Low = Math.Min(bars[^1].Low, snap.Last),
                };
                bars[^1] = last;
            }

            return bars;
        }

        var intraday = new List<ChartBar>();
        var carryPrice = anchorPrice;
        var today = NseCashSession.IstToday();
        foreach (var day in tradingDays)
        {
            var sessionStart = new DateTime(day.Year, day.Month, day.Day, 9, 15, 0, DateTimeKind.Unspecified);
            var sessionEnd = new DateTime(day.Year, day.Month, day.Day, 15, 30, 0, DateTimeKind.Unspecified);
            var loopEnd = day == today ? now.DateTime : sessionEnd;
            if (loopEnd < sessionStart)
            {
                continue;
            }

            var rng = new Random(HashCode.Combine(snap.Name, interval, day));
            var price = carryPrice;
            for (var t = sessionStart; t <= loopEnd; t = t.AddMinutes(stepMinutes))
            {
                var move = ((decimal)rng.NextDouble() * 2m - 1m) * tick;
                var open = price;
                var close = Math.Clamp(
                    open + move,
                    snap.S2 > 0 ? snap.S2 * 0.995m : open * 0.99m,
                    snap.B2 > 0 ? snap.B2 * 1.005m : open * 1.01m);
                var wick = tick * 0.6m;
                var high = Math.Max(open, close) + wick;
                var low = Math.Min(open, close) - wick;
                var utc = new DateTimeOffset(t, ist.GetUtcOffset(t));
                intraday.Add(new ChartBar(utc.ToUnixTimeSeconds(), open, high, low, close));
                price = close;
            }

            carryPrice = price;
        }

        if (intraday.Count == 0)
        {
            var utcNow = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            intraday.Add(new ChartBar(utcNow - 300, anchorPrice, anchorPrice + tick, anchorPrice - tick, anchorPrice));
            intraday.Add(new ChartBar(utcNow, anchorPrice, anchorPrice + tick, anchorPrice - tick, anchorPrice));
        }

        return intraday;
    }

    /// <summary>
    /// Synthesizes intraday 5m/15m/60m bars from daily OHLC candles.
    /// Used as a fallback for indices (e.g. SENSEX) whose Dhan intraday historical API
    /// returns empty but whose daily candles are reliable. Each daily bar's price path
    /// is distributed across the 09:15–15:30 session using a smooth open→mid→close arc.
    /// </summary>
    private static List<DayCandle> SynthesizeIntradayFromDailyCandles(
        IReadOnlyList<DayCandle> dailyCandles,
        string mapped,
        string boardName,
        decimal liveAnchor,
        DateTimeOffset nowIst)
    {
        var ist = IndiaStandardTime.Zone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(nowIst, ist).Date);
        var stepMinutes = mapped switch
        {
            "minute"   => 1,
            "15minute" => 15,
            "60minute" => 60,
            _          => 5,
        };

        var result = new List<DayCandle>(dailyCandles.Count * (75 / stepMinutes + 1));

        // Build ordered list of distinct calendar days with valid bars
        var dayGroups = dailyCandles
            .GroupBy(c => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist).Date))
            .OrderBy(g => g.Key)
            .ToList();

        foreach (var group in dayGroups)
        {
            var dayDate = group.Key;
            if (!NseCashSession.IsTradingDay(dayDate))
            {
                continue;
            }

            var rows = group.OrderBy(c => c.Time).ToList();
            var dayOpen  = rows[0].Open  > 0 ? rows[0].Open  : rows[0].Close;
            var dayHigh  = rows.Max(r => r.High);
            var dayLow   = rows.Min(r => r.Low);
            var dayClose = rows[^1].Close > 0 ? rows[^1].Close : dayOpen;

            if (dayOpen <= 0 || dayClose <= 0)
            {
                continue;
            }

            // For today's (incomplete) session use the live anchor as close
            var isToday = dayDate == today;
            var effectiveClose = isToday && liveAnchor > 0 ? liveAnchor : dayClose;

            // Determine session window
            var sessionStart = new DateTime(dayDate.Year, dayDate.Month, dayDate.Day, 9, 15, 0);
            var sessionEnd   = new DateTime(dayDate.Year, dayDate.Month, dayDate.Day, 15, 25, 0);
            if (isToday)
            {
                var nowLocal = TimeZoneInfo.ConvertTime(nowIst, ist).DateTime;
                if (nowLocal < sessionStart)
                {
                    continue;
                }

                sessionEnd = nowLocal < sessionEnd ? new DateTime(nowLocal.Year, nowLocal.Month, nowLocal.Day,
                    (int)(nowLocal.TimeOfDay.TotalMinutes / stepMinutes) * stepMinutes / 60,
                    (int)(nowLocal.TimeOfDay.TotalMinutes / stepMinutes) * stepMinutes % 60, 0) : sessionEnd;
            }

            // Total bars in the session
            var totalMinutes = (int)(sessionEnd - sessionStart).TotalMinutes;
            if (totalMinutes < stepMinutes)
            {
                continue;
            }

            var totalBars = totalMinutes / stepMinutes + 1;
            if (totalBars < 1)
            {
                continue;
            }

            // Smooth path: open → (open+close)/2 at midpoint → close at end
            // High bar is placed at ~25% through, low bar at ~65% through the session.
            var midClose  = (dayOpen + effectiveClose) / 2m;
            var highBarIdx = Math.Max(0, totalBars / 4);
            var lowBarIdx  = Math.Max(0, totalBars * 2 / 3);
            if (effectiveClose < dayOpen)
            {
                // Downtrend — high early, low late
                highBarIdx = totalBars / 6;
                lowBarIdx  = totalBars * 4 / 5;
            }
            else
            {
                highBarIdx = totalBars * 4 / 5;
                lowBarIdx  = totalBars / 6;
            }

            var prevClose = dayOpen;
            for (var i = 0; i <= totalBars; i++)
            {
                var t = sessionStart.AddMinutes(i * stepMinutes);
                if (t > sessionEnd)
                {
                    break;
                }

                // Linear interpolation along open→midClose→close path
                var progress = totalBars == 0 ? 1m : (decimal)i / totalBars;
                decimal target;
                if (progress <= 0.5m)
                {
                    target = dayOpen + (midClose - dayOpen) * (progress * 2m);
                }
                else
                {
                    target = midClose + (effectiveClose - midClose) * ((progress - 0.5m) * 2m);
                }

                var barOpen  = prevClose;
                var barClose = target;
                var barHigh  = i == highBarIdx ? dayHigh  : Math.Max(barOpen, barClose) + 0.05m;
                var barLow   = i == lowBarIdx  ? dayLow   : Math.Min(barOpen, barClose) - 0.05m;
                barHigh = Math.Max(barHigh, Math.Max(barOpen, barClose));
                barLow  = Math.Min(barLow,  Math.Min(barOpen, barClose));

                var utc = new DateTimeOffset(DateTime.SpecifyKind(t, DateTimeKind.Unspecified), ist.GetUtcOffset(t));
                result.Add(new DayCandle(utc, barOpen, barHigh, barLow, barClose));
                prevClose = barClose;
            }
        }

        return result.OrderBy(c => c.Time).ToList();
    }

    /// <summary>
    /// Returns true if the price for <paramref name="symbol"/> has changed enough to warrant
    /// a SignalR chart-live push. Tracks the last pushed value; resets when price moves ≥ 0.05.
    /// This avoids flooding SignalR with identical bars when the market is calm.
    /// </summary>
    private bool HasPriceMovedForPush(string symbol, decimal newLast)
    {
        if (_lastPublishedLtp.TryGetValue(symbol, out var prev) &&
            Math.Abs(newLast - prev) < 0.05m)
        {
            return false;
        }
        _lastPublishedLtp[symbol] = newLast;
        return true;
    }

    /// <summary>
    /// Tick driver — uses <see cref="PeriodicTimer"/> so ticks are:
    /// • strictly sequential (no concurrent TickAsync calls, no semaphore needed)
    /// • self-throttling (if TickAsync takes >1 s the missed period is dropped, not stacked)
    /// • allocation-efficient (no fire-and-forget Task per tick, no _busy CAS)
    /// </summary>
    private async Task RunTickLoopAsync(CancellationToken ct)
    {
        // 3-second initial delay to allow startup services to settle.
        try { await Task.Delay(TimeSpan.FromSeconds(3), ct); }
        catch (OperationCanceledException) { return; }

        using var periodic = new PeriodicTimer(TimeSpan.FromSeconds(1));
        while (!ct.IsCancellationRequested)
        {
            try
            {
                if (!await periodic.WaitForNextTickAsync(ct))
                {
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }

            try
            {
                await TickAsync();
            }
            catch (Exception ex)
            {
                _log.LogWarning(ex, "RunTickLoopAsync: TickAsync threw unexpectedly; continuing.");
            }
        }
    }

    private async Task TickAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        var cycleFailed = false;
        string? cycleError = null;
        try
        {
            if (_dhan?.PreferDhanForDisplay == true && _dhan.IsActive)
            {
                // Always keep the BOARD clock alive when Dhan is configured —
                // even if the Dhan WebSocket is temporarily down or reconnecting.
                // ShouldFailOverBoardLtpToMStock() must NOT freeze the board clock;
                // the WS may be reconnecting but the tick loop is still live.
                var shouldFailOver = ShouldFailOverBoardLtpToMStock();
                lock (_gate)
                {
                    _feed = shouldFailOver ? "Dhan ltp (ws reconnecting)" : DhanFeedLabel();
                    _updatedAt = DateTimeOffset.UtcNow;
                }

                // When Dhan WS is down and mStock WebSocket is also not healthy,
                // fire a background REST refresh to keep per-symbol prices updated.
                // We do NOT await here — the clock must tick every second regardless
                // of how long the REST calls take (429 back-offs, slow API, etc.).
                if (shouldFailOver && Broker.HasSession &&
                    _wsHealth?.ReceivedWithin(TimeSpan.FromSeconds(12)) != true)
                {
                    FireRefreshLiveBackground();
                }
            }
            else if (Broker.HasSession)
            {
                // mStock-only path (no Dhan configured):
                // keep the board clock alive whenever the mStock WebSocket is healthy.
                // Only fire REST polling when the WebSocket has gone stale (>12 s).
                if (_wsHealth?.ReceivedWithin(TimeSpan.FromSeconds(12)) == true)
                {
                    lock (_gate)
                    {
                        _updatedAt = DateTimeOffset.UtcNow;
                    }
                }
                else
                {
                    // Also update clock here so BOARD never freezes in mStock-only mode.
                    lock (_gate) { _updatedAt = DateTimeOffset.UtcNow; }
                    FireRefreshLiveBackground();
                }
            }
            else
            {
                MockWalk();
                var pushNames = new List<string>();
                lock (_gate)
                {
                    foreach (var symbol in _symbols)
                    {
                        if (symbol.Last <= 0)
                        {
                            continue;
                        }

                        RecordIntradayTick(symbol.Name, symbol.Last, symbol.TodayOpen);

                        // Only SignalR-push symbols that are actively watched AND whose price moved.
                        if (_chartLiveStream.HasWatchers(symbol.Name) &&
                            HasPriceMovedForPush(symbol.Name, symbol.Last))
                        {
                            pushNames.Add(symbol.Name);
                        }
                    }
                }

                // Push all watched symbols in parallel — chart live pushes are I/O bound.
                await Task.WhenAll(pushNames.Select(PublishChartLiveAsync));
            }
        }
        catch (Exception ex)
        {
            cycleFailed = true;
            cycleError = ex.Message;
            _log.LogWarning(ex, "Board tick failed; keeping last snapshot.");
            lock (_gate)
            {
                _feed = $"{_brokers.ActiveDisplayName} error";
            }
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
            if (cycleFailed)
            {
                _workerHeartbeats.Pulse(
                    MonitoredWorkerNames.MockMarketService,
                    WorkerRunStatus.Degraded,
                    cycleError);
            }
            else
            {
                _workerHeartbeats.Pulse(
                    MonitoredWorkerNames.MockMarketService,
                    WorkerRunStatus.Running,
                    markSuccessfulExecution: true);
            }
        }
    }

    /// <summary>
    /// Fires <see cref="RefreshLiveAsync"/> as a background task.
    /// The <see cref="_refreshLiveInProgress"/> guard prevents pile-up of concurrent runs.
    /// Never awaited from <see cref="TickAsync"/> so the BOARD clock ticks every 1 s
    /// regardless of API latency or 429 back-offs.
    /// </summary>
    private void FireRefreshLiveBackground()
    {
        if (Interlocked.CompareExchange(ref _refreshLiveInProgress, 1, 0) != 0)
        {
            return; // A refresh is already in flight — skip.
        }

        // Outside the cash session BrokerQuoteGate rejects every broker LTP, while per-second polling
        // exhausts the m.Stock quote limit that option chains and strategies share.
        if (!NseCashSession.IsLiveIntradayWindowNow())
        {
            var now = DateTimeOffset.UtcNow;
            var every = McxTradingSession.IsLiveIntradayWindowNow() ? McxOnlyQuoteRefreshEvery : OffSessionQuoteRefreshEvery;
            if (now - _lastOffSessionQuoteRefreshUtc < every)
            {
                Interlocked.Exchange(ref _refreshLiveInProgress, 0);
                return;
            }

            _lastOffSessionQuoteRefreshUtc = now;
        }

        _ = RefreshLiveAsync()
            .ContinueWith(_ => Interlocked.Exchange(ref _refreshLiveInProgress, 0),
                TaskScheduler.Default);
    }

    private async Task RefreshLiveAsync()
    {
        if (_dhan?.PreferDhanForDisplay == true && _dhan.IsActive && !ShouldFailOverBoardLtpToMStock())
        {
            return;
        }

        using var refreshBudget = new CancellationTokenSource(TimeSpan.FromSeconds(14));
        IReadOnlyDictionary<string, QuoteSnap> quotes;
        try
        {
            quotes = await Broker.GetOhlcAsync(refreshBudget.Token);
        }
        catch (OperationCanceledException)
        {
            _log.LogWarning("Live OHLC refresh timed out; keeping last snapshot.");
            return;
        }
        if (quotes.Count == 0)
        {
            _log.LogWarning("{Broker} OHLC returned no mapped symbols.", _brokers.ActiveDisplayName);
            if (!Broker.HasSession)
            {
                lock (_gate)
                {
                    _feed = "session expired — request OTP";
                }

                return;
            }

            var ltp = await Broker.GetLtpAsync(refreshBudget.Token);
            if (ltp.Count == 0)
            {
                lock (_gate)
                {
                    _feed = !Broker.HasSession ? "session expired — reconnect broker" : $"{_brokers.ActiveDisplayName} (quotes empty)";
                }

                return;
            }

            var ltpPushNames = new List<string>();
            lock (_gate)
            {
                foreach (var symbol in _symbols)
                {
                    if (UseDhanLtpForBoardSymbol(symbol.Name))
                    {
                        continue;
                    }

                    if (ltp.TryGetValue(symbol.Name, out var last) && last > 0 && !StreamBlocksRest(symbol, last))
                    {
                        var decision = BrokerQuoteGate.EvaluateLastPrice(
                            symbol.Name,
                            last,
                            symbol.Last,
                            symbol.TodayOpen,
                            symbol.PreviousClose);
                        if (decision.Accept)
                        {
                            symbol.Last = last;
                            _liveLastAcceptedAt[symbol.Name] = DateTimeOffset.UtcNow;
                            RecordIntradayTick(symbol.Name, last, symbol.TodayOpen);
                        }
                        else
                        {
                            LogQuoteReject(symbol.Name, last, decision);
                        }
                        if (_chartLiveStream.HasWatchers(symbol.Name) &&
                            HasPriceMovedForPush(symbol.Name, symbol.Last))
                        {
                            ltpPushNames.Add(symbol.Name);
                        }
                    }
                }

                _feed = $"{_brokers.ActiveDisplayName} ltp";
                _updatedAt = DateTimeOffset.UtcNow;
            }

            // Push all in parallel — I/O bound SignalR calls benefit from concurrency.
            await Task.WhenAll(ltpPushNames.Select(PublishChartLiveAsync));

            return;
        }

        var livePushNames = new List<string>();
        lock (_gate)
        {
            foreach (var symbol in _symbols)
            {
                if (!quotes.TryGetValue(symbol.Name, out var q))
                {
                    continue;
                }

                ApplyBrokerQuote(symbol, q);
                if (_chartLiveStream.HasWatchers(symbol.Name) &&
                    HasPriceMovedForPush(symbol.Name, symbol.Last))
                {
                    livePushNames.Add(symbol.Name);
                }
            }

            _feed = $"{_brokers.ActiveDisplayName} live";
            _updatedAt = DateTimeOffset.UtcNow;
        }

        // Parallel push — SignalR sends are I/O bound; no benefit to serialising them.
        await Task.WhenAll(livePushNames.Select(PublishChartLiveAsync));

        ScheduleIndexChartWarmup();
        await RefreshMissingBoardQuotesAsync(quotes.Keys, refreshBudget.Token);
        await RefreshUnpricedSeedQuotesAsync(refreshBudget.Token);

        // Fire zone-history refresh in the background — never block TickAsync on this.
        // A slow chart API call here (38 s+) would hold _busy=1 and freeze the BOARD clock.
        // The _zoneHistoryRefreshInProgress guard prevents pile-up of concurrent runs.
        if (Interlocked.CompareExchange(ref _zoneHistoryRefreshInProgress, 1, 0) == 0)
        {
            _ = RefreshIndexZoneHistoryIfNeededAsync(CancellationToken.None)
                .ContinueWith(_ => Interlocked.Exchange(ref _zoneHistoryRefreshInProgress, 0),
                    TaskScheduler.Default);
        }
    }

    private async Task RefreshMissingBoardQuotesAsync(
        IEnumerable<string> quotedBoardNames,
        CancellationToken ct)
    {
        var quoted = quotedBoardNames.ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<LiveSymbol> missing;
        lock (_gate)
        {
            missing = _symbols
                .Where(s => !quoted.Contains(s.Name) || LooksLikeUnpricedSeed(s))
                .OrderByDescending(LooksLikeUnpricedSeed)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        if (missing.Count == 0)
        {
            return;
        }

        const int batchSize = 12;
        var start = _missingQuoteCursor % missing.Count;
        _missingQuoteCursor = (start + batchSize) % Math.Max(missing.Count, 1);
        var batch = missing.Skip(start).Take(batchSize).ToList();
        if (batch.Count < batchSize && start > 0)
        {
            batch.AddRange(missing.Take(batchSize - batch.Count));
        }

        foreach (var symbol in batch)
        {
            try
            {
                var quote = await Broker.GetBoardQuoteAsync(symbol.Name, ct);
                if (quote is null || quote.Last <= 0)
                {
                    continue;
                }

                lock (_gate)
                {
                    ApplyBrokerQuote(symbol, quote);
                    _updatedAt = DateTimeOffset.UtcNow;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Single-symbol quote failed for {Name}", symbol.Name);
            }
        }
    }

    private static bool LooksLikeUnpricedSeed(LiveSymbol symbol) =>
        BoardQuoteVerification.IsCatalogPlaceholderPrice(ToQuoteFields(symbol));

    private static BoardQuoteVerification.LiveSymbolFields ToQuoteFields(LiveSymbol symbol) =>
        new(
            symbol.Name,
            symbol.Last,
            symbol.TodayOpen,
            symbol.YesterdayHigh,
            symbol.YesterdayLow,
            symbol.PreviousClose,
            symbol.InstrumentToken,
            symbol.DataTimestamp);

    private async Task PrimeAllBoardQuotesAsync(CancellationToken ct)
    {
        await PrimeBoardEquityQuotesAsync(ct);
    }

    private async Task RefreshUnpricedSeedQuotesAsync(CancellationToken ct)
    {
        List<LiveSymbol> unpriced;
        lock (_gate)
        {
            unpriced = _symbols.Where(LooksLikeUnpricedSeed).ToList();
        }

        if (unpriced.Count == 0)
        {
            return;
        }

        var names = unpriced.Select(s => s.Name).ToList();
        IReadOnlyDictionary<string, decimal> ltp;
        try
        {
            ltp = await Broker.GetLtpForBoardNamesAsync(names, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogDebug(ex, "LTP backfill failed for {Count} seed-priced symbols.", names.Count);
            ltp = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        }

        var resolved = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        lock (_gate)
        {
            foreach (var symbol in unpriced)
            {
                if (!ltp.TryGetValue(symbol.Name, out var last) || last <= 0)
                {
                    continue;
                }

                if (ApplyBrokerLast(symbol, last))
                {
                    resolved.Add(symbol.Name);
                }
            }

            if (resolved.Count > 0)
            {
                _updatedAt = DateTimeOffset.UtcNow;
            }
        }

        foreach (var symbol in unpriced.Where(s => !resolved.Contains(s.Name)).Take(10))
        {
            try
            {
                var quote = await Broker.GetBoardQuoteAsync(symbol.Name, ct);
                if (quote is null || quote.Last <= 0)
                {
                    continue;
                }

                lock (_gate)
                {
                    ApplyBrokerQuote(symbol, quote);
                    _updatedAt = DateTimeOffset.UtcNow;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "OHLC backfill failed for seed-priced {Name}", symbol.Name);
            }
        }
    }

    private bool IsStreamOwningLast(string name) =>
        _streamTickAt.TryGetValue(name, out var at) && DateTimeOffset.UtcNow - at < StreamTickOwnsLastFor
        && !_streamDrift.IsDistrusted(name, DateTimeOffset.UtcNow);

    /// <summary>True when a fresh stream tick should win over this REST quote; false once the stream is judged stale.</summary>
    private bool StreamBlocksRest(LiveSymbol symbol, decimal restLast)
    {
        if (!IsStreamOwningLast(symbol.Name))
        {
            return false;
        }

        var now = DateTimeOffset.UtcNow;
        if (!_streamDrift.ObserveRestWhileStreamOwns(symbol.Name, symbol.Last, restLast, now))
        {
            return true;
        }

        if (!_streamDriftLogAt.TryGetValue(symbol.Name, out var loggedAt) || now - loggedAt > TimeSpan.FromMinutes(5))
        {
            _streamDriftLogAt[symbol.Name] = now;
            _log.LogWarning(
                "Stream price for {Name} looks stale ({Stream} vs broker REST {Rest}); using REST for {Seconds}s.",
                symbol.Name,
                symbol.Last,
                restLast,
                StreamDriftGuard.DistrustFor.TotalSeconds);
        }

        return false;
    }

    private bool TryGetStoredTodaySession(string name, DateOnly today, out StoredSessionSnapshot snapshot)
    {
        snapshot = null!;
        return _storedSessionDate == today
            && NseCashSession.IsTradingDay(today)
            && !CommodityUniverse.IsCommodity(name)
            && _storedSession.TryGetValue(name, out snapshot!)
            && snapshot.Open > 0;
    }

    private async Task StoredSessionLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(StoredSessionRefreshEvery, ct);
                var zonesReset = await RefreshStoredSessionAsync(ct);
                if (zonesReset > 0 && MarketDataReady)
                {
                    await RunZoneConsistencyPassAsync(fullPass: false, ct);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Stored session refresh failed.");
            }
        }
    }

    /// <returns>Number of symbols whose verified zones were built on a wrong today-open and need a rebuild.</returns>
    private async Task<int> RefreshStoredSessionAsync(CancellationToken ct)
    {
        if (_candleStore is null)
        {
            return 0;
        }

        var sessionDate = NseCashSession.LastTradedSessionDate();
        var snapshots = await _candleStore.ReadSessionSnapshotsAsync(sessionDate, ct);
        if (snapshots.Count == 0)
        {
            return 0;
        }

        int priced;
        int zonesReset;
        lock (_gate)
        {
            _storedSession = snapshots;
            _storedSessionDate = sessionDate;
            (priced, zonesReset) = ApplyStoredSessionSnapshotsLocked();
            if (priced > 0 || zonesReset > 0)
            {
                _updatedAt = DateTimeOffset.UtcNow;
            }
        }

        if (priced > 0 || zonesReset > 0)
        {
            _log.LogInformation(
                "Stored session {Date}: priced {Priced} symbols from candles, corrected today-open for {ZonesReset} zone sets.",
                sessionDate,
                priced,
                zonesReset);
        }

        return zonesReset;
    }

    private (int Priced, int ZonesReset) ApplyStoredSessionSnapshotsLocked()
    {
        var today = TodayIst();
        var sessionIsToday = _storedSessionDate == today && NseCashSession.IsTradingDay(today);
        var offSession = !NseCashSession.IsLiveIntradayWindowNow();
        var priced = 0;
        var zonesReset = 0;
        foreach (var symbol in _symbols)
        {
            if (CommodityUniverse.IsCommodity(symbol.Name)
                || !_storedSession.TryGetValue(symbol.Name, out var snap)
                || snap.Close <= 0)
            {
                continue;
            }

            if (!IndexUniverse.IsIndex(symbol.Name) && !IsStreamOwningLast(symbol.Name))
            {
                var unpriced = LooksLikeUnpricedSeed(symbol);
                var liveSinceLastBar = _liveLastAcceptedAt.TryGetValue(symbol.Name, out var liveAt)
                    && liveAt >= snap.LastBarUtc;
                if (unpriced || (offSession && !liveSinceLastBar))
                {
                    if (symbol.Last != snap.Close)
                    {
                        symbol.Last = snap.Close;
                        priced++;
                    }

                    if (symbol.DataTimestamp is null || symbol.DataTimestamp < snap.LastBarUtc)
                    {
                        symbol.DataTimestamp = snap.LastBarUtc;
                    }
                }

                var previousClose = sessionIsToday ? snap.PreviousClose : snap.Close;
                if (previousClose > 0
                    && (symbol.PreviousClose <= 0
                        || Math.Abs(symbol.PreviousClose - previousClose) / previousClose > 0.12m))
                {
                    symbol.PreviousClose = previousClose;
                }

                if (sessionIsToday
                    && snap.Open > 0
                    && !symbol.ZonesVerified
                    && (symbol.TodayOpen <= 0 || Math.Abs(symbol.TodayOpen - snap.Open) / snap.Open > 0.12m))
                {
                    symbol.TodayOpen = snap.Open;
                }
            }

            if (sessionIsToday
                && snap.Open > 0
                && symbol.ZonesVerified
                && symbol.VerifiedTradeDate == today
                && symbol.TodayOpen > 0
                && Math.Abs(symbol.TodayOpen - snap.Open) / snap.Open > 0.01m
                && !(_zoneOpenCorrectedOn.TryGetValue(symbol.Name, out var correctedOn) && correctedOn == today))
            {
                _log.LogInformation(
                    "Zone today-open for {Symbol} was {Wrong}; session candles opened at {Open}. Rebuilding zones.",
                    symbol.Name,
                    symbol.TodayOpen,
                    snap.Open);
                symbol.TodayOpen = snap.Open;
                symbol.HistoryLoaded = false;
                symbol.ZonesVerified = false;
                symbol.ZoneFailReason = "today-open-corrected";
                _zoneOpenCorrectedOn[symbol.Name] = today;
                zonesReset++;
            }
        }

        return (priced, zonesReset);
    }

    private bool ApplyBrokerLast(LiveSymbol symbol, decimal last)
    {
        if (StreamBlocksRest(symbol, last))
        {
            return false;
        }

        var decision = BrokerQuoteGate.EvaluateLastPrice(
            symbol.Name,
            last,
            symbol.Last,
            symbol.TodayOpen,
            symbol.PreviousClose);
        if (!decision.Accept)
        {
            LogQuoteReject(symbol.Name, last, decision);
            return false;
        }

        symbol.Last = last;
        symbol.DataTimestamp = DateTimeOffset.UtcNow;
        _liveLastAcceptedAt[symbol.Name] = DateTimeOffset.UtcNow;
        RepairCorruptIndexTodayOpen(symbol);
        RecordIntradayTick(symbol.Name, last, symbol.TodayOpen);
        return true;
    }

    public async Task ApplyDhanReferenceQuotesAsync(
        IReadOnlyDictionary<string, QuoteSnap> quotes,
        CancellationToken ct = default,
        bool applyAllBoardMatches = false)
    {
        if (quotes.Count == 0)
        {
            return;
        }

        if (ShouldFailOverBoardLtpToMStock())
        {
            return;
        }

        var pushNames = new List<string>();
        lock (_gate)
        {
            foreach (var symbol in _symbols)
            {
                if (!applyAllBoardMatches && !UseDhanLtpForBoardSymbol(symbol.Name))
                {
                    continue;
                }

                if (!quotes.TryGetValue(symbol.Name, out var q) || q.Last <= 0)
                {
                    continue;
                }

                ApplyDhanReferenceQuote(symbol, q);
                if (_chartLiveStream.HasWatchers(symbol.Name))
                {
                    pushNames.Add(symbol.Name);
                }
            }

            _feed = DhanFeedLabel();
            _updatedAt = DateTimeOffset.UtcNow;
        }

        foreach (var name in pushNames.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            await PublishChartLiveAsync(name);
        }
    }

    private void ApplyDhanReferenceQuote(LiveSymbol symbol, QuoteSnap q)
    {
        if (q.Last <= 0)
        {
            return;
        }

        symbol.Last = q.Last;
        symbol.DataTimestamp = q.Timestamp ?? DateTimeOffset.UtcNow;
        if (q.Open > 0)
        {
            symbol.TodayOpen = q.Open;
        }

        if (q.Close > 0 && symbol.PreviousClose <= 0)
        {
            symbol.PreviousClose = q.Close;
        }

        if (q.InstrumentToken > 0)
        {
            symbol.InstrumentToken = q.InstrumentToken;
        }

        if (!string.IsNullOrWhiteSpace(q.Exchange))
        {
            symbol.Exchange = q.Exchange;
        }

        if (IndexUniverse.IsIndex(symbol.Name))
        {
            RepairCorruptIndexTodayOpen(symbol);
            if (!symbol.ZonesVerified)
            {
                _ = TryLoadZoneHistoryAsync(symbol, CancellationToken.None);
            }
        }
        RecordIntradayTick(symbol.Name, q.Last, symbol.TodayOpen > 0 ? symbol.TodayOpen : q.Open);
    }

    private void ApplyBrokerQuote(LiveSymbol symbol, QuoteSnap q)
    {
        if (q.Last <= 0)
        {
            return;
        }

        if (UseDhanLtpForBoardSymbol(symbol.Name))
        {
            return;
        }

        var lastDecision = BrokerQuoteGate.EvaluateLastPrice(
            symbol.Name,
            q.Last,
            symbol.Last,
            symbol.TodayOpen,
            symbol.PreviousClose);
        if (lastDecision.Accept && !StreamBlocksRest(symbol, q.Last))
        {
            symbol.Last = q.Last;
            _liveLastAcceptedAt[symbol.Name] = DateTimeOffset.UtcNow;
            RepairCorruptIndexTodayOpen(symbol);
            RecordIntradayTick(symbol.Name, q.Last, q.Open > 0 ? q.Open : symbol.TodayOpen);

            // If the zone's previousClose is more than 20% away from the live price, the zone
            // archive is stale (e.g. stock dropped significantly since zones were last built).
            // Invalidate so the history loop rebuilds zones from current daily candles.
            if (!IndexUniverse.IsIndex(symbol.Name)
                && symbol.ZonesVerified
                && symbol.PreviousClose > 0
                && q.Last > 0
                && Math.Abs(q.Last - symbol.PreviousClose) / symbol.PreviousClose > 0.20m)
            {
                _log.LogInformation(
                    "Zone drift detected for {Symbol}: livePrice={Live} prevClose={Prev} — invalidating stale zone archive.",
                    symbol.Name, q.Last, symbol.PreviousClose);
                symbol.ZonesVerified = false;
            }
        }
        else
        {
            LogQuoteReject(symbol.Name, q.Last, lastDecision);
        }

        if (BrokerQuoteGate.ShouldApplyTodayOpen(symbol.Name, q.Open, symbol.Last, symbol.TodayOpen, symbol.PreviousClose))
        {
            symbol.TodayOpen = q.Open;
        }

        if (q.Close > 0)
        {
            symbol.PreviousClose = q.Close;
        }

        if (q.InstrumentToken > 0)
        {
            symbol.InstrumentToken = q.InstrumentToken;
            symbol.Exchange = string.IsNullOrWhiteSpace(q.Exchange)
                ? IndexUniverse.DefaultExchange(symbol.Name)
                : q.Exchange;
        }

        symbol.Bid = q.Bid;
        symbol.Ask = q.Ask;
        symbol.Volume = q.Volume;
        symbol.OpenInterest = q.OpenInterest;
        symbol.DataTimestamp = q.Timestamp ?? DateTimeOffset.UtcNow;
    }

    private void LogQuoteReject(string name, decimal incoming, BrokerQuoteGate.LastPriceDecision decision)
    {
        var now = DateTimeOffset.UtcNow;
        if (_quoteRejectLogThrottle.TryGetValue(name, out var last) && (now - last).TotalSeconds < 120)
        {
            return;
        }

        _quoteRejectLogThrottle[name] = now;
        _log.LogWarning(
            "Rejected broker LTP for {Name}: {Incoming} ({Reason}, anchor {Anchor}).",
            name,
            incoming,
            decision.Reason,
            decision.Anchor);
    }

    private async Task RefreshIndexZoneHistoryIfNeededAsync(CancellationToken ct)
    {
        if (!MarketDataReady)
        {
            return;
        }

        List<LiveSymbol> pending;
        lock (_gate)
        {
            pending = _symbols
                .Where(s => IndexUniverse.IsIndex(s.Name) && !s.HistoryLoaded)
                .ToList();
        }

        foreach (var symbol in pending)
        {
            try
            {
                var candles = await LoadZoneDayCandlesAsync(symbol, ct);
                if (candles.Count >= 2)
                {
                    ApplyHistory(symbol, candles, ZoneHistorySource(symbol));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Index zone refresh failed for {Name}", symbol.Name);
            }
        }
    }

    private async Task LoadHistoryLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            if (!MarketDataReady)
            {
                await Task.Delay(2000, ct);
                continue;
            }

            LiveSymbol? next;
            lock (_gate)
            {
                next = _symbols
                .Where(s => !s.HistoryLoaded && CanLoadZoneHistory(s))
                .OrderBy(s => IndexUniverse.IsIndex(s.Name) ? 0 : 1)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .FirstOrDefault();
            }

            if (next is null)
            {
                await Task.Delay(15000, ct);
                continue;
            }

            try
            {
                var candles = await LoadZoneDayCandlesAsync(next, ct);
                if (candles.Count >= 2)
                {
                    ApplyHistory(next, candles, ZoneHistorySource(next));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogWarning(ex, "Historical load failed for {Name}", next.Name);
            }

            await Task.Delay(1100, ct);
        }
    }

    private async Task PrimeBrokerZoneHistoryAsync(CancellationToken ct)
    {
        await Task.Delay(800, ct);
        for (var round = 0; round < 40 && !ct.IsCancellationRequested; round++)
        {
            if (!MarketDataReady)
            {
                return;
            }

            List<LiveSymbol> batch;
            lock (_gate)
            {
                batch = _symbols
                    .Where(s => !s.HistoryLoaded && CanLoadZoneHistory(s))
                    .OrderBy(s => IndexUniverse.IsIndex(s.Name) ? 0 : 1)
                    .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                    .Take(4)
                    .ToList();
            }

            if (batch.Count == 0)
            {
                return;
            }

            foreach (var symbol in batch)
            {
                try
                {
                    var candles = await LoadZoneDayCandlesAsync(symbol, ct);
                    if (candles.Count >= 2)
                    {
                        ApplyHistory(symbol, candles, ZoneHistorySource(symbol));
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    _log.LogWarning(ex, "Zone history prime failed for {Name}", symbol.Name);
                }
            }

            await Task.Delay(1200, ct);
        }
    }

    private async Task TryLoadZoneHistoryAsync(LiveSymbol symbol, CancellationToken ct)
    {
        if (symbol.HistoryLoaded)
        {
            return;
        }

        if (!MarketDataReady || !CanLoadZoneHistory(symbol))
        {
            return;
        }

        try
        {
            var candles = await LoadZoneDayCandlesAsync(symbol, ct);
            if (candles.Count >= 2)
            {
                ApplyHistory(symbol, candles, ZoneHistorySource(symbol));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Zone history load failed for {Name}", symbol.Name);
        }
    }

    private bool ApplyHistory(LiveSymbol symbol, IReadOnlyList<DayCandle> candles, string source)
    {
        if (candles.Count < 2)
        {
            _log.LogDebug("Zone history for {Name}: only {Count} day candles; will retry.", symbol.Name, candles.Count);
            return false;
        }

        var ist = IndiaStandardTime.Zone;
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist).Date);
        var anchor = ResolveZonePriceAnchor(symbol);
        var scaled = anchor > 0
            ? ChartBarSanitizer.TryRescaleUniformDrift(candles, anchor)
            : candles.ToList();
        var completed = ZoneOhlcConsistency.CompletedSessionsFromDayCandles(scaled, today);
        if (completed.Count < 2)
        {
            _log.LogDebug("Zone history for {Name}: only {Count} completed sessions; will retry.", symbol.Name, completed.Count);
            return false;
        }

        decimal todayOpen;
        decimal? calendarTodayBarOpen;
        decimal? storedTodayOpen = null;
        lock (_gate)
        {
            var todayBar = scaled.LastOrDefault(c =>
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist).Date) == today);
            calendarTodayBarOpen = todayBar is not null && todayBar.Open > 0 ? todayBar.Open : null;
            if (todayBar is not null && todayBar.Open > 0)
            {
                symbol.TodayOpen = todayBar.Open;
            }

            var hasStoredToday = TryGetStoredTodaySession(symbol.Name, today, out var storedToday);
            if (calendarTodayBarOpen is null && hasStoredToday)
            {
                storedTodayOpen = storedToday.Open;
                calendarTodayBarOpen = storedToday.Open;
                symbol.TodayOpen = storedToday.Open;
            }

            if (BoardQuoteVerification.IsCatalogPlaceholderPrice(ToQuoteFields(symbol)))
            {
                var fallbackLast = hasStoredToday ? storedToday.Close : completed[^1].Close;
                if (fallbackLast > 0)
                {
                    symbol.Last = fallbackLast;
                }

                if (symbol.TodayOpen <= 101m && todayBar is not null && todayBar.Close > 0)
                {
                    symbol.TodayOpen = todayBar.Open > 0 ? todayBar.Open : todayBar.Close;
                }
            }

            symbol.Candles = scaled.ToList();
            todayOpen = symbol.TodayOpen;
        }

        var (tradeDate, resolvedOpen) = ZoneOhlcConsistency.ResolveZoneTradeContext(
            today,
            completed,
            todayOpen,
            calendarTodayBarOpen);
        var yesterday = completed[^1];
        resolvedOpen = storedTodayOpen ?? RepairIndexTodayOpenIfCorrupt(
            symbol,
            resolvedOpen,
            new DayCandle(default, yesterday.Open, yesterday.High, yesterday.Low, yesterday.Close));
        lock (_gate)
        {
            symbol.TodayOpen = resolvedOpen;
            todayOpen = resolvedOpen;
        }

        var built = ZoneOhlcConsistency.BuildFromSessions(completed, todayOpen, tradeDate, source);
        var verify = ZoneOhlcConsistency.Verify(symbol.Name, built, anchor);
        if (!verify.Ok)
        {
            _log.LogWarning(
                "Zone verify failed for {Name} via {Source}: {Reason}",
                symbol.Name,
                source,
                verify.Reason);
            if (TryApplyArchivedZoneInputs(symbol, today, todayOpen, anchor))
            {
                return true;
            }

            lock (_gate)
            {
                symbol.HistoryLoaded = false;
                symbol.ZonesVerified = false;
                symbol.ZoneFailReason = verify.Reason;
            }

            return false;
        }

        if (!PassesOracleGate(symbol.Name, built, anchor))
        {
            lock (_gate)
            {
                symbol.ZonesVerified = false;
                symbol.ZoneFailReason = "oracle-mismatch";
            }

            if (TryApplyArchivedZoneInputs(symbol, today, todayOpen, anchor))
            {
                return true;
            }

            return false;
        }

        ApplyVerifiedZoneInputs(symbol, built, completed);
        _zoneArchive.RecordVerified(symbol.Name, built, completed);
        _log.LogInformation(
            "Zone levels for {Name} ({Source}): yH={YH} yL={YL} open={Open} B1={B1} B2={B2} S1={S1} S2={S2}",
            symbol.Name,
            source,
            built.YesterdayHigh,
            built.YesterdayLow,
            built.TodayOpen,
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.B1(built.YesterdayHigh, built.TodayOpen)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.B2(built.HighTwoDaysAgo, built.YesterdayHigh)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.S1(built.YesterdayLow, built.TodayOpen)),
            NiftyZoneFormula.RoundLine(NiftyZoneFormula.S2(built.LowTwoDaysAgo, built.YesterdayLow)));
        return true;
    }

    public async Task RunZoneConsistencyPassAsync(bool fullPass, CancellationToken ct)
    {
        if (!Broker.HasSession && (_dhan is null || !_dhan.IsActive))
        {
            return;
        }

        if (fullPass)
        {
            await PrimePhase1b1ZoneTargetsAsync(ct);
        }

        List<LiveSymbol> targets;
        lock (_gate)
        {
            targets = _symbols
                .Where(s => fullPass || !s.ZonesVerified || s.VerifiedTradeDate != TodayIst())
                .OrderBy(s => IndexUniverse.IsIndex(s.Name) ? 0 : 1)
                .ThenBy(s => s.ZonesVerified ? 1 : 0)
                .ThenByDescending(s => s.Last > 0 && s.DataTimestamp is not null)
                .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
                .Take(fullPass ? 120 : 24)
                .ToList();
        }

        if (fullPass && _dhan?.IsActive == true)
        {
            await PrimeIndexZonesFromDhanAsync(ct);
            await PrimeEquityZonesFromDhanAsync(ct);
        }

        foreach (var symbol in targets)
        {
            ct.ThrowIfCancellationRequested();
            if (symbol.ZonesVerified && symbol.VerifiedTradeDate == TodayIst() && !fullPass)
            {
                continue;
            }

            try
            {
                var candles = await LoadZoneDayCandlesAsync(symbol, ct);
                var source = _dhan?.CanLoadCharts(symbol.Name) == true
                    ? ZoneOhlcConsistency.SourceDhan
                    : ZoneOhlcConsistency.SourceBroker;
                if (candles.Count >= 2)
                {
                    ApplyHistory(symbol, candles, source);
                }
                else
                {
                    TryApplyArchivedZoneInputs(symbol, TodayIst(), symbol.TodayOpen, ResolveZonePriceAnchor(symbol));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _log.LogDebug(ex, "Zone consistency pass failed for {Name}", symbol.Name);
            }

            await Task.Delay(400, ct);
        }
    }

    public ZoneHealthResponse BuildZoneHealth()
    {
        var rows = new List<ZoneHealthRow>();
        bool? nseOracle = null;
        bool? bseOracle = null;
        lock (_gate)
        {
            foreach (var s in _symbols.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase))
            {
                var snap = ToSnapshot(s);
                var oracle = ZoneOhlcConsistency.OracleFor(s.Name);
                var oracleRow = _symbols.FirstOrDefault(x =>
                    x.Name.Equals(oracle, StringComparison.OrdinalIgnoreCase));
                var oracleOk = oracleRow?.ZonesVerified == true;
                if (oracle.Equals(ZoneOhlcConsistency.NseOracleSymbol, StringComparison.OrdinalIgnoreCase))
                {
                    nseOracle = oracleOk;
                }

                if (oracle.Equals(ZoneOhlcConsistency.BseOracleSymbol, StringComparison.OrdinalIgnoreCase))
                {
                    bseOracle = oracleOk;
                }

                rows.Add(new ZoneHealthRow(
                    s.Name,
                    s.ZonesVerified,
                    snap.QuoteVerified,
                    s.ZoneSource ?? "",
                    ResolveZoneFailReason(s),
                    oracle,
                    oracleOk,
                    snap.TodayOpen,
                    snap.YesterdayHigh,
                    snap.YesterdayLow,
                    snap.B2,
                    snap.B1,
                    snap.S1,
                    snap.S2));
            }
        }

        var oracleHealthy = (nseOracle ?? false) && (bseOracle ?? false);
        return new ZoneHealthResponse(
            DateTimeOffset.UtcNow,
            _feed,
            ZoneOhlcConsistency.NseOracleSymbol,
            ZoneOhlcConsistency.BseOracleSymbol,
            oracleHealthy,
            rows.Count(r => r.ZonesVerified),
            rows.Count(r => !r.ZonesVerified),
            rows);
    }

    private static DateOnly TodayIst()
    {
        var ist = IndiaStandardTime.Zone;
        return DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist).Date);
    }

    private static string? ResolveZoneFailReason(LiveSymbol s)
    {
        if (s.ZonesVerified)
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(s.ZoneFailReason))
        {
            return s.ZoneFailReason;
        }

        if (BoardQuoteVerification.IsCatalogPlaceholderPrice(ToQuoteFields(s)))
        {
            return "placeholder-catalog";
        }

        if (!s.HistoryLoaded)
        {
            return "awaiting-history";
        }

        if (s.HighTwoDaysAgo <= 0 || s.LowTwoDaysAgo <= 0)
        {
            return "missing-2day-ohlc";
        }

        return "pending-verify";
    }

    private void PrepareSymbolForZonePrime(LiveSymbol symbol)
    {
        if (_dhan?.TryGetCachedQuote(symbol.Name, out var quote) == true && quote.Last > 0)
        {
            var fields = ToQuoteFields(symbol);
            if (symbol.Last <= 0
                || BoardQuoteVerification.IsCatalogPlaceholderPrice(fields)
                || Math.Abs(symbol.Last - quote.Last) / quote.Last > 0.12m)
            {
                symbol.Last = quote.Last;
                if (quote.Open > 0)
                {
                    symbol.TodayOpen = quote.Open;
                }
            }
        }

        if (!symbol.ZonesVerified && symbol.YesterdayHigh <= 0)
        {
            symbol.YesterdayLow = 0;
            symbol.HighTwoDaysAgo = 0;
            symbol.LowTwoDaysAgo = 0;
            if (symbol.Last > 0
                && symbol.TodayOpen > 0
                && Math.Abs(symbol.TodayOpen - symbol.Last) / symbol.Last > 0.05m)
            {
                symbol.TodayOpen = 0;
            }
        }
    }

    /// <summary>When zones and LTP diverge (seed vs Dhan daily), pick an LTP on the same scale as B1/S1 for Sabo mark only.</summary>
    private decimal CoerceLastForSaboMark(
        decimal displayLast,
        decimal b1,
        decimal s1,
        decimal previousClose,
        LiveSymbol symbol)
    {
        if (b1 <= 0 || s1 <= 0 || displayLast <= 0)
        {
            return displayLast;
        }

        if (IsNearSaboBand(displayLast, b1, s1))
        {
            return displayLast;
        }

        var anchor = ResolveZonePriceAnchor(symbol);
        if (anchor > 0 && IsNearSaboBand(anchor, b1, s1))
        {
            return anchor;
        }

        if (previousClose > 0 && IsNearSaboBand(previousClose, b1, s1))
        {
            return previousClose;
        }

        if (symbol.Candles.Count > 0)
        {
            var sessionClose = symbol.Candles[^1].Close;
            if (IsNearSaboBand(sessionClose, b1, s1))
            {
                return sessionClose;
            }
        }

        return displayLast;
    }

    private static bool IsNearSaboBand(decimal price, decimal b1, decimal s1)
    {
        if (price <= 0)
        {
            return false;
        }

        var mid = (b1 + s1) / 2m;
        var pivot = mid > 0 ? mid : b1;
        return Math.Abs(price - pivot) / pivot <= 0.12m;
    }

    private decimal ResolveZonePriceAnchor(LiveSymbol symbol)
    {
        if (_dhan?.TryGetCachedQuote(symbol.Name, out var dhanQuote) == true && dhanQuote.Last > 0)
        {
            if (symbol.Last <= 0)
            {
                return dhanQuote.Last;
            }

            var deviation = Math.Abs(symbol.Last - dhanQuote.Last) / dhanQuote.Last;
            if (deviation > 0.12m || BoardQuoteVerification.IsCatalogPlaceholderPrice(ToQuoteFields(symbol)))
            {
                return dhanQuote.Last;
            }
        }

        if (symbol.Last > 0 && symbol.PreviousClose > 0)
        {
            var drift = Math.Abs(symbol.Last - symbol.PreviousClose) / symbol.PreviousClose;
            if (drift > 0.12m)
            {
                return symbol.PreviousClose;
            }
        }

        if (symbol.Last > 0)
        {
            return symbol.Last;
        }

        if (symbol.PreviousClose > 0)
        {
            return symbol.PreviousClose;
        }

        return 0;
    }

    private void ApplyVerifiedZoneInputs(
        LiveSymbol symbol,
        ZoneOhlcConsistency.ZoneInputs inputs,
        IReadOnlyList<ZoneOhlcConsistency.SessionDay> completed)
    {
        lock (_gate)
        {
            symbol.TodayOpen = inputs.TodayOpen;
            symbol.YesterdayHigh = inputs.YesterdayHigh;
            symbol.YesterdayLow = inputs.YesterdayLow;
            symbol.HighTwoDaysAgo = inputs.HighTwoDaysAgo;
            symbol.LowTwoDaysAgo = inputs.LowTwoDaysAgo;
            if (symbol.PreviousClose == 0 && inputs.PreviousClose > 0)
            {
                symbol.PreviousClose = inputs.PreviousClose;
            }

            symbol.HistoryLoaded = true;
            symbol.ZonesVerified = true;
            symbol.ZoneSource = inputs.Source;
            symbol.ZoneFailReason = null;
            symbol.VerifiedTradeDate = inputs.VerifiedForTradeDate;
            symbol.ZoneOracleSymbol = ZoneOhlcConsistency.OracleFor(symbol.Name);
            _ = completed;
        }
    }

    private bool TryApplyArchivedZoneInputs(LiveSymbol symbol, DateOnly tradeDate, decimal todayOpen, decimal anchor)
    {
        if (!_zoneArchive.TryRebuildInputs(symbol.Name, tradeDate, todayOpen, out var rebuilt))
        {
            if (!_zoneArchive.TryGetVerifiedInputs(symbol.Name, tradeDate, out rebuilt))
            {
                return false;
            }
        }

        var verify = ZoneOhlcConsistency.Verify(symbol.Name, rebuilt with { Source = ZoneOhlcConsistency.SourceArchive }, anchor);
        if (!verify.Ok)
        {
            return false;
        }

        ApplyVerifiedZoneInputs(symbol, verify.Inputs!, []);
        _log.LogWarning("Zone levels for {Name} restored from archive ({Source}).", symbol.Name, ZoneOhlcConsistency.SourceArchive);
        return true;
    }

    private bool PassesOracleGate(string symbolName, ZoneOhlcConsistency.ZoneInputs inputs, decimal anchor)
    {
        if (!IndexUniverse.IsIndex(symbolName))
        {
            return true;
        }

        var oracle = ZoneOhlcConsistency.OracleFor(symbolName);
        if (symbolName.Equals(oracle, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        LiveSymbol? oracleRow;
        lock (_gate)
        {
            oracleRow = _symbols.FirstOrDefault(s => s.Name.Equals(oracle, StringComparison.OrdinalIgnoreCase));
        }

        if (oracleRow is null)
        {
            return true;
        }

        return oracleRow.ZonesVerified || inputs.Source == ZoneOhlcConsistency.SourceArchive;
    }

    private async Task<IReadOnlyList<DayCandle>> LoadZoneDayCandlesAsync(LiveSymbol symbol, CancellationToken ct)
    {
        var dhan = await TryDhanZoneDayCandlesAsync(symbol, ct);
        IReadOnlyList<DayCandle> broker = [];
        if (Broker.HasSession && (symbol.InstrumentToken > 0 || IndexUniverse.IsIndex(symbol.Name)))
        {
            broker = await BrokerDayCandlesAsync(symbol, ct);
        }

        if (_dhan?.PreferDhanForDisplay == true && _dhan.CanLoadCharts(symbol.Name) && dhan.Count >= 2)
        {
            return dhan;
        }

        if (IndexUniverse.IsIndex(symbol.Name) && dhan.Count >= 2)
        {
            return dhan;
        }

        if (dhan.Count >= 3 && broker.Count < 3)
        {
            return dhan;
        }

        if (dhan.Count >= 3 && broker.Count >= 3)
        {
            var anchor = ResolveZonePriceAnchor(symbol);
            var brokerScore = ScoreDayCandles(symbol.Name, broker, anchor);
            var dhanScore = ScoreDayCandles(symbol.Name, dhan, anchor);
            return dhanScore >= brokerScore ? dhan : broker;
        }

        return broker.Count > 0 ? broker : dhan;
    }

    private static int ScoreDayCandles(string name, IReadOnlyList<DayCandle> candles, decimal anchor)
    {
        if (candles.Count < 2 || anchor <= 0)
        {
            return 0;
        }

        var today = TodayIst();
        var completed = ZoneOhlcConsistency.CompletedSessionsFromDayCandles(candles, today);
        if (completed.Count < 2)
        {
            return candles.Count;
        }

        var open = candles[^1].Open;
        var built = ZoneOhlcConsistency.BuildFromSessions(completed, open, today, ZoneOhlcConsistency.SourceBroker);
        return ZoneOhlcConsistency.Verify(name, built, anchor).Ok ? 100 + candles.Count : candles.Count;
    }

    private async Task<IReadOnlyList<DayCandle>> TryDhanZoneDayCandlesAsync(LiveSymbol symbol, CancellationToken ct)
    {
        if (_dhan?.CanLoadCharts(symbol.Name) != true)
        {
            return [];
        }

        try
        {
            var ist = IndiaStandardTime.Zone;
            var nowIst = ChartSessionMerger.IstNow();
            var from = new DateTimeOffset(
                DateTime.SpecifyKind(nowIst.Date.AddDays(-28).AddHours(9).AddMinutes(15), DateTimeKind.Unspecified),
                ist.GetUtcOffset(nowIst));
            var to = ChartSessionMerger.IsCashSessionOpen(nowIst)
                ? nowIst
                : ChartSessionMerger.SessionEndIst(nowIst.Date);
            var daily = await _dhan.GetBoardCandlesAsync(symbol.Name, "day", from, to, ct);
            if (daily.Count == 0)
            {
                return [];
            }

            var anchor = ResolveZonePriceAnchor(symbol);
            return anchor > 0
                ? ChartBarSanitizer.TryRescaleUniformDrift(daily, anchor)
                : daily.ToList();
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Dhan zone day candles failed for {Name}", symbol.Name);
            return [];
        }
    }

    private async Task<IReadOnlyList<DayCandle>> BrokerDayCandlesAsync(LiveSymbol symbol, CancellationToken ct)
    {
        var day = await Broker.GetDayCandlesAsync(symbol.Exchange, symbol.InstrumentToken, ct);

        if (day.Count >= 3)
        {
            return day;
        }

        var ist = IndiaStandardTime.Zone;
        var nowIst = ChartSessionMerger.IstNow();
        var fromIst = ChartSessionMerger.SessionStartIst(nowIst.Date.AddDays(-25));
        var toIst = ChartSessionMerger.IsCashSessionOpen(nowIst)
            ? nowIst
            : ChartSessionMerger.SessionEndIst(nowIst.Date);
        var exchange = string.IsNullOrWhiteSpace(symbol.Exchange) ? "NSE" : symbol.Exchange;
        if (symbol.Name.Equals("SENSEX", StringComparison.OrdinalIgnoreCase))
        {
            exchange = "BSE";
        }

        var intraday = await HistoricalChartLoader.LoadChunkedForBoardAsync(
            Broker,
            symbol.Name,
            exchange,
            symbol.InstrumentToken,
            "5minute",
            fromIst,
            toIst,
            5,
            ct);
        if (intraday.Count == 0)
        {
            return day;
        }

        var aggregated = AggregateCalendarDays(intraday, ist);
        _log.LogInformation(
            "Zone day candles for {Name}: daily API={Daily}, aggregated from 5m={Agg}",
            symbol.Name,
            day.Count,
            aggregated.Count);
        return aggregated.Count > day.Count ? aggregated : day;
    }

    private static List<DayCandle> AggregateCalendarDays(IReadOnlyList<DayCandle> candles, TimeZoneInfo ist) =>
        candles
            .GroupBy(c => TimeZoneInfo.ConvertTime(c.Time, ist).Date)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.OrderBy(c => c.Time).ToList();
                return new DayCandle(
                    rows[0].Time,
                    rows[0].Open,
                    rows.Max(r => r.High),
                    rows.Min(r => r.Low),
                    rows[^1].Close);
            })
            .ToList();

    private Task<IReadOnlyList<DayCandle>> BrokerCandlesAsync(
        string boardName,
        string exchange,
        int token,
        string interval,
        DateTimeOffset? fromIst,
        DateTimeOffset? toIst,
        CancellationToken ct)
    {
        return Broker.GetCandlesAsync(exchange, token, interval, fromIst, toIst, ct);
    }

    /// <summary>m.Stock intraday feed has full today session; historical often returns only a few today bars.</summary>
    private async Task<IReadOnlyList<DayCandle>> LoadSessionCandlesAsync(
        string boardName,
        string exchange,
        int token,
        string interval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        if (_dhan?.CanLoadCharts(boardName) == true)
        {
            try
            {
                var dhan = await _dhan.GetBoardCandlesAsync(boardName, interval, fromIst, toIst, ct);
                if (dhan.Count > 0)
                {
                    return dhan;
                }
            }
            catch (Exception exn)
            {
                _log.LogDebug(exn, "Dhan session candles failed for {Name} {Interval}", boardName, interval);
            }
        }

        if (!Broker.HasSession || token == 0)
        {
            return [];
        }

        try
        {
            var intraday = await Broker.GetIntradayCandlesAsync(exchange, token, interval, ct);
            if (intraday.Count > 0)
            {
                // If the app started mid-session, the streaming buffer only has bars from
                // connection time. Check whether the morning session (from 9:15 IST) is
                // covered; if there is a gap > 10 minutes, backfill via the historical API.
                var ist = IndiaStandardTime.Zone;
                var firstBarIst = TimeZoneInfo.ConvertTime(intraday[0].Time, ist);
                var sessionStartIst = TimeZoneInfo.ConvertTime(fromIst, ist);
                if (firstBarIst - sessionStartIst > TimeSpan.FromMinutes(10))
                {
                    try
                    {
                        // Fetch the missing morning window up to just before the first streaming bar.
                        var gapTo = intraday[0].Time.AddMinutes(-1);
                        var morning = await Broker.GetCandlesAsync(exchange, token, interval, fromIst, gapTo, ct);
                        if (morning.Count > 0)
                        {
                            _log.LogInformation(
                                "Chart {Board} {Interval}: backfilled {N} morning bar(s) from {Start} to {End} (gap-fill).",
                                boardName, interval, morning.Count,
                                sessionStartIst.ToString("HH:mm"), firstBarIst.ToString("HH:mm"));
                            return morning.Concat(intraday).OrderBy(c => c.Time).ToList();
                        }
                    }
                    catch (Exception gapEx)
                    {
                        _log.LogDebug(gapEx, "Gap-fill GetCandlesAsync failed for {Board} {Interval}", boardName, interval);
                    }
                }

                return intraday;
            }
        }
        catch (Exception exn)
        {
            _log.LogDebug(exn, "Intraday {Interval} failed for {Exchange}/{Token}", interval, exchange, token);
        }

        return await Broker.GetCandlesAsync(exchange, token, interval, fromIst, toIst, ct);
    }

    private static List<DayCandle> AggregateCompletedTradingDays(
        IReadOnlyList<DayCandle> candles,
        TimeZoneInfo ist,
        DateTime todayIst)
    {
        return candles
            .GroupBy(c => TimeZoneInfo.ConvertTime(c.Time, ist).Date)
            .Where(g => g.Key < todayIst)
            .OrderBy(g => g.Key)
            .Select(g =>
            {
                var rows = g.OrderBy(c => c.Time).ToList();
                return new DayCandle(
                    rows[0].Time,
                    rows[0].Open,
                    rows.Max(r => r.High),
                    rows.Min(r => r.Low),
                    rows[^1].Close);
            })
            .ToList();
    }

    private void MockWalk()
    {
        EnsureDemoZoneSeeds();
        lock (_gate)
        {
            foreach (var symbol in _symbols)
            {
                var step = symbol.Name switch
                {
                    "NIFTY" or "FINNIFTY" => 8m,
                    "BANKNIFTY" => 18m,
                    "SENSEX" => 40m,
                    _ => Math.Max(0.05m, symbol.TodayOpen * 0.0006m),
                };
                var next = symbol.Last + ((decimal)_rng.NextDouble() * 2m - 1m) * step;
                var floor = Math.Min(symbol.S2, symbol.TodayOpen) * 0.992m;
                var ceil = Math.Max(symbol.B2, symbol.TodayOpen) * 1.008m;
                symbol.Last = Math.Clamp(next, floor, ceil);
            }

            _feed = "awaiting broker login (demo prices)";
            _updatedAt = DateTimeOffset.UtcNow;
        }
    }

    private void EnsureDemoZoneSeeds()
    {
        if (_demoZoneSeedsApplied || Broker.HasSession)
        {
            return;
        }

        lock (_gate)
        {
            if (_demoZoneSeedsApplied || Broker.HasSession)
            {
                return;
            }

            foreach (var seed in _store.LoadOrSeed())
            {
                var symbol = _symbols.FirstOrDefault(s => s.Name.Equals(seed.Name, StringComparison.OrdinalIgnoreCase));
                if (symbol is null)
                {
                    continue;
                }

                symbol.HighTwoDaysAgo = seed.HighTwoDaysAgo;
                symbol.LowTwoDaysAgo = seed.LowTwoDaysAgo;
                symbol.YesterdayHigh = seed.YesterdayHigh;
                symbol.YesterdayLow = seed.YesterdayLow;
                symbol.TodayOpen = seed.TodayOpen;
                var inputs = new ZoneOhlcConsistency.ZoneInputs(
                    symbol.TodayOpen,
                    symbol.YesterdayHigh,
                    symbol.YesterdayLow,
                    symbol.HighTwoDaysAgo,
                    symbol.LowTwoDaysAgo,
                    seed.LastSeed,
                    "demo-seed",
                    TodayIst());
                if (ZoneOhlcConsistency.Verify(symbol.Name, inputs, seed.LastSeed).Ok)
                {
                    symbol.ZonesVerified = true;
                    symbol.ZoneSource = "demo-seed";
                    symbol.ZoneOracleSymbol = ZoneOhlcConsistency.OracleFor(symbol.Name);
                    symbol.VerifiedTradeDate = TodayIst();
                }
            }

            _demoZoneSeedsApplied = true;
        }
    }

    private static void RepairCorruptIndexTodayOpen(LiveSymbol symbol)
    {
        if (!IndexUniverse.IsIndex(symbol.Name) || symbol.TodayOpen <= 0 || symbol.Last <= 0)
        {
            return;
        }

        var reference = symbol.PreviousClose > 0 ? symbol.PreviousClose : symbol.Last;
        if (reference <= 0)
        {
            return;
        }

        if (Math.Abs(symbol.TodayOpen - reference) / reference <= 0.07m)
        {
            return;
        }

        if (Math.Abs(symbol.Last - reference) / reference <= 0.07m)
        {
            symbol.TodayOpen = symbol.Last;
        }
    }

    private static decimal RepairIndexTodayOpenIfCorrupt(LiveSymbol symbol, decimal todayOpen, DayCandle yesterday)
    {
        if (!IndexUniverse.IsIndex(symbol.Name) || todayOpen <= 0)
        {
            return todayOpen;
        }

        var reference = symbol.Last > 0 ? symbol.Last : symbol.PreviousClose;
        if (reference <= 0 && yesterday.Close > 0)
        {
            reference = yesterday.Close;
        }

        if (reference <= 0)
        {
            return todayOpen;
        }

        if (Math.Abs(todayOpen - reference) / reference <= 0.07m)
        {
            return todayOpen;
        }

        if (symbol.Candles.Count > 0)
        {
            var ist = IndiaStandardTime.Zone;
            var today = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist).Date;
            var todayBar = symbol.Candles
                .Select(c => (c, local: TimeZoneInfo.ConvertTime(c.Time, ist).Date))
                .Where(t => t.local == today)
                .Select(t => t.c)
                .LastOrDefault();
            if (todayBar is not null)
            {
                var repaired = todayBar.Open > 0 ? todayBar.Open : todayBar.Close;
                if (repaired > 0)
                {
                    return repaired;
                }
            }
        }

        return reference;
    }

    private decimal ResolveChartPriceAnchor(string boardName)
    {
        lock (_gate)
        {
            var sym = _symbols.FirstOrDefault(s =>
                string.Equals(s.Name, boardName, StringComparison.OrdinalIgnoreCase));
            if (sym is not null && sym.Last > 0)
            {
                return sym.Last;
            }
        }

        if (_dhan?.TryGetCachedQuote(boardName, out var q) == true && q.Last > 0)
        {
            return q.Last;
        }

        return 0;
    }

    private decimal ResolveIndexDisplayLast(LiveSymbol s)
    {
        if (NseCashSession.IsLiveIntradayWindowNow())
        {
            return s.Last;
        }

        lock (_gate)
        {
            if (_intradayTicks.TryGetValue(s.Name, out var ticks) && ticks.Count > 0)
            {
                var lastSessionTick = ticks
                    .Where(t => NseCashSession.IsTradingDay(DateOnly.FromDateTime(t.TimeIst.Date)))
                    .OrderByDescending(t => t.TimeIst)
                    .FirstOrDefault();
                if (lastSessionTick is not null && lastSessionTick.Last > 0)
                {
                    return lastSessionTick.Last;
                }
            }
        }

        if (_chartResponseCache.TryGetValue(ChartCacheKey(s.Name, "5minute", ChartLoadDepth.Full), out var cached)
            && cached.Chart.Candles.Count > 0)
        {
            return cached.Chart.Candles[^1].Close;
        }

        if (s.Candles.Count > 0)
        {
            return s.Candles[^1].Close;
        }

        if (s.PreviousClose > 0)
        {
            return s.PreviousClose;
        }

        return s.Last;
    }

    private SymbolSnapshot ToSnapshot(LiveSymbol s)
    {
        if (Broker.HasSession && !s.HistoryLoaded && s.YesterdayHigh > 0 && s.Last > 0
            && s.YesterdayHigh > s.Last * 1.04m)
        {
            lock (_gate)
            {
                if (!s.HistoryLoaded)
                {
                    s.YesterdayHigh = 0;
                    s.YesterdayLow = 0;
                    s.HighTwoDaysAgo = 0;
                    s.LowTwoDaysAgo = 0;
                }
            }
        }

        var b1 = NiftyZoneFormula.B1(s.YesterdayHigh, s.TodayOpen);
        var s1 = NiftyZoneFormula.S1(s.YesterdayLow, s.TodayOpen);
        var b2 = NiftyZoneFormula.B2(s.HighTwoDaysAgo, s.YesterdayHigh);
        var s2 = NiftyZoneFormula.S2(s.LowTwoDaysAgo, s.YesterdayLow);
        var mid = NiftyZoneFormula.S(s.YesterdayHigh, s.YesterdayLow, s.TodayOpen);
        var prev = s.PreviousClose;
        if (prev == 0m || prev == s.Last)
        {
            prev = s.TodayOpen;
        }

        var indexSessionClose = IndexUniverse.IsIndex(s.Name) ? ResolveIndexDisplayLast(s) : (decimal?)null;
        var indexQuoteTimestamp = IndexUniverse.IsIndex(s.Name) ? ResolveIndexQuoteTimestamp(s) : null;
        var dhanReferenceLtp = _dhan?.PreferDhanLtpFor(s.Name) == true;
        var quoteDisplay = QuoteSourceResolver.Resolve(
            ToSymbolState(s),
            Broker.HasSession,
            indexSessionClose,
            indexQuoteTimestamp,
            dhanReferenceLtp);
        var displayLast = quoteDisplay.Last;
        var quoteVerified = displayLast > 0 && quoteDisplay.Quality != QuoteSourceQuality.Placeholder;
        if (BoardQuoteVerification.IsCatalogPlaceholderPrice(ToQuoteFields(s)))
        {
            var anchor = BoardQuoteVerification.PriceAnchor(ToQuoteFields(s));
            if (anchor > 0 && s.ZonesVerified)
            {
                displayLast = anchor;
                quoteVerified = true;
                quoteDisplay = new QuoteDisplay(
                    anchor,
                    QuoteSourceQuality.FallbackClose,
                    quoteDisplay.QuoteTimestamp);
            }
            else
            {
                displayLast = 0;
                quoteVerified = false;
                quoteDisplay = new QuoteDisplay(0, QuoteSourceQuality.Placeholder, quoteDisplay.QuoteTimestamp);
            }
        }

        var zoneInputsReady = s.ZonesVerified
            && s.TodayOpen > 0
            && s.YesterdayHigh > 0
            && s.YesterdayLow > 0
            && s.HighTwoDaysAgo > 0
            && s.LowTwoDaysAgo > 0;

        if (zoneInputsReady)
        {
            displayLast = CoerceLastForSaboMark(displayLast, b1, s1, prev, s);
        }

        if (!IndexUniverse.IsIndex(s.Name)
            && prev > 0
            && displayLast > 0
            && Math.Abs(displayLast - prev) / prev > 0.15m)
        {
            displayLast = prev;
        }

        if (prev <= 101m
            && s.ZonesVerified
            && s.YesterdayHigh > 0
            && s.YesterdayLow > 0
            && (prev < s.YesterdayLow * 0.95m || prev > s.YesterdayHigh * 1.05m))
        {
            if (displayLast > 101m)
            {
                prev = displayLast;
            }
            else
            {
                var zoneRef = BoardQuoteVerification.PriceAnchor(ToQuoteFields(s));
                if (zoneRef > 0 && !BoardQuoteVerification.IsCatalogPlaceholderPrice(
                        new BoardQuoteVerification.LiveSymbolFields(
                            s.Name,
                            zoneRef,
                            s.TodayOpen,
                            s.YesterdayHigh,
                            s.YesterdayLow,
                            zoneRef,
                            s.InstrumentToken,
                            s.DataTimestamp)))
                {
                    prev = zoneRef;
                }
            }
        }

        var mark = quoteVerified
            ? NiftyZoneFormula.Mark(s.Name, displayLast, b1, s1, s.TodayOpen)
            : NiftyZoneFormula.RangeBound;

        var zonesVerified = zoneInputsReady
            && s.TodayOpen > 0
            && s.YesterdayHigh > 0
            && s.YesterdayLow > 0
            && s.HighTwoDaysAgo > 0
            && s.LowTwoDaysAgo > 0
            && ZoneOhlcConsistency.ZonesMatchFormula(
                s.Name,
                new ZoneOhlcConsistency.ZoneInputs(
                    s.TodayOpen,
                    s.YesterdayHigh,
                    s.YesterdayLow,
                    s.HighTwoDaysAgo,
                    s.LowTwoDaysAgo,
                    s.PreviousClose,
                    s.ZoneSource ?? "",
                    s.VerifiedTradeDate),
                NiftyZoneFormula.RoundLine(b2),
                NiftyZoneFormula.RoundLine(b1),
                NiftyZoneFormula.RoundLine(mid),
                NiftyZoneFormula.RoundLine(s1),
                NiftyZoneFormula.RoundLine(s2));

        if (!zonesVerified)
        {
            b2 = 0;
            b1 = 0;
            mid = 0;
            s1 = 0;
            s2 = 0;
        }

        var placeholderRow = BoardQuoteVerification.IsCatalogPlaceholderPrice(ToQuoteFields(s));
        var pubTodayOpen = placeholderRow
            ? 0
            : zonesVerified || IndexUniverse.IsIndex(s.Name) || s.HistoryLoaded
                ? NiftyZoneFormula.RoundLine(s.TodayOpen)
                : 0;
        var pubYesterdayHigh = zonesVerified ? NiftyZoneFormula.RoundLine(s.YesterdayHigh) : 0;
        var pubYesterdayLow = zonesVerified ? NiftyZoneFormula.RoundLine(s.YesterdayLow) : 0;
        var pubHigh2 = zonesVerified ? NiftyZoneFormula.RoundLine(s.HighTwoDaysAgo) : 0;
        var pubLow2 = zonesVerified ? NiftyZoneFormula.RoundLine(s.LowTwoDaysAgo) : 0;

        return new SymbolSnapshot(
            s.Name,
            NiftyZoneFormula.RoundLine(displayLast),
            pubTodayOpen,
            pubYesterdayHigh,
            pubYesterdayLow,
            pubHigh2,
            pubLow2,
            NiftyZoneFormula.RoundLine(b2),
            NiftyZoneFormula.RoundLine(b1),
            NiftyZoneFormula.RoundLine(mid),
            NiftyZoneFormula.RoundLine(s1),
            NiftyZoneFormula.RoundLine(s2),
            mark,
            quoteVerified && NiftyZoneFormula.IsTightRange(s.Name, b1, s1, s.TodayOpen),
            NiftyZoneFormula.RoundLine(prev),
            s.Exchange,
            s.InstrumentToken > 0 ? s.InstrumentToken : null,
            s.Bid,
            s.Ask,
            s.Volume,
            s.OpenInterest,
            s.DataTimestamp,
            quoteVerified,
            quoteDisplay.Quality,
            quoteDisplay.QuoteTimestamp,
            zonesVerified,
            s.ZoneSource ?? "",
            s.ZoneOracleSymbol ?? ZoneOhlcConsistency.OracleFor(s.Name));
    }

    private DateTimeOffset? ResolveIndexQuoteTimestamp(LiveSymbol s)
    {
        if (NseCashSession.IsLiveIntradayWindowNow())
        {
            return s.DataTimestamp ?? DateTimeOffset.UtcNow;
        }

        lock (_gate)
        {
            if (_intradayTicks.TryGetValue(s.Name, out var ticks) && ticks.Count > 0)
            {
                var lastSessionTick = ticks
                    .Where(t => NseCashSession.IsTradingDay(DateOnly.FromDateTime(t.TimeIst.Date)))
                    .OrderByDescending(t => t.TimeIst)
                    .FirstOrDefault();
                if (lastSessionTick is not null)
                {
                    return lastSessionTick.TimeIst;
                }
            }
        }

        if (_chartResponseCache.TryGetValue(ChartCacheKey(s.Name, "5minute", ChartLoadDepth.Full), out var cached)
            && cached.Chart.Candles.Count > 0)
        {
            var barTime = cached.Chart.Candles[^1].Time;
            return DateTimeOffset.FromUnixTimeSeconds(barTime);
        }

        return QuoteSourceResolver.LastSessionCloseInstant(ToSymbolState(s));
    }

    public async Task<ChartDebugResponse?> BuildChartDebugReportAsync(
        string name,
        string interval,
        ChartLoadDepth depth,
        CancellationToken ct)
    {
        var mapped = interval switch
        {
            "1m" or "minute" => "minute",
            "15m" or "15minute" => "15minute",
            "1h" or "60minute" => "60minute",
            "1D" or "day" => "day",
            "5m" => "5minute",
            _ => interval is "5minute" or "minute" or "15minute" or "60minute" or "day" ? interval : "5minute",
        };

        LiveSymbol? symbol;
        lock (_gate)
        {
            symbol = _symbols.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        if (symbol is null)
        {
            var ensured = await EnsureSymbolAsync(name, ct);
            if (ensured is not null)
            {
                lock (_gate)
                {
                    symbol = _symbols.FirstOrDefault(s =>
                        s.Name.Equals(ensured.Name, StringComparison.OrdinalIgnoreCase));
                }
            }
        }

        if (symbol is null)
        {
            return null;
        }

        var (fromIst, toIst) = ChartDebugWindowIst(mapped, depth);
        var pipeline = new List<ChartDebugPipelineStep>();
        IReadOnlyList<ChartBar> dhanRestBars = [];
        if (_dhan?.CanLoadCharts(name) == true)
        {
            var dhanRaw = await _dhan.GetBoardCandlesAsync(name, mapped, fromIst, toIst, ct);
            dhanRestBars = ChartSessionMerger.ToBars(dhanRaw);
            pipeline.Add(DebugStep("1_dhanRest_GetBoardCandlesAsync", dhanRestBars));
        }

        var seedToken = symbol.InstrumentToken > 0
            ? symbol.InstrumentToken
            : IndexUniverse.DefaultInstrumentToken(symbol.Name);
        var exchange = string.IsNullOrWhiteSpace(symbol.Exchange)
            ? IndexUniverse.DefaultExchange(symbol.Name)
            : symbol.Exchange;
        var exchanges = IndexUniverse.ChartExchanges(symbol.Name, exchange);

        IReadOnlyList<DayCandle> brokerCandles = [];
        var fromDhan = false;
        var dhanResampled = false;
        var brokerLoaded = false;
        foreach (var tryToken in IndexUniverse.ChartInstrumentTokens(symbol.Name, seedToken))
        {
            var loaded = await LoadBrokerIntradayCandlesAsync(symbol.Name, mapped, exchanges, tryToken, depth, ct);
            if (loaded.Candles.Count == 0)
            {
                continue;
            }

            brokerCandles = loaded.Candles;
            fromDhan = loaded.FromDhan;
            dhanResampled = loaded.DhanResampled;
            pipeline.Add(DebugStep("2_loadBrokerIntradayCandlesAsync", ChartSessionMerger.ToBars(brokerCandles)));
            brokerLoaded = true;
            break;
        }

        if (!brokerLoaded)
        {
            pipeline.Add(DebugStep("2_loadBrokerIntradayCandlesAsync", []));
        }

        var served = await ChartAsync(symbol.Name, mapped, ct, depth);
        if (served is null)
        {
            return null;
        }

        var apiBars = served.Candles.ToList();
        pipeline.Add(DebugStep("3_chartAsync_apiResponse", apiBars));

        var resolveBars = SimulateClientResolveChartCandlesForApply(apiBars, served.ChartSource);
        pipeline.Add(DebugStep("4_frontend_resolveChartCandlesForApply", resolveBars));

        var setDataBars = SimulateClientSetData(resolveBars);
        pipeline.Add(DebugStep("5_frontend_setData_toTvCandles", setDataBars));

        var mapping = BuildChartDebugMapping(name, mapped, fromIst, toIst);
        var comparison = CompareDebugBarsToDhanRest(dhanRestBars, setDataBars);

        var visible = setDataBars.Select(DebugOhlc).ToList();
        return new ChartDebugResponse(
            served.ChartSource,
            served.Name,
            mapped,
            visible.Count,
            visible.Count > 0 ? visible[0] : null,
            visible.Count > 0 ? visible[^1] : null,
            visible,
            pipeline,
            mapping with
            {
                SymbolMappingNote =
                    $"{mapping.SymbolMappingNote} | loadBroker FromDhan={fromDhan} Resampled={dhanResampled}",
            },
            comparison);
    }

    private static (DateTimeOffset From, DateTimeOffset To) ChartDebugWindowIst(string mapped, ChartLoadDepth depth)
    {
        var ist = IndiaStandardTime.Zone;
        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var sessionEndLocal = nowIst.Date.AddHours(15).AddMinutes(30);
        var toIst = nowIst > new DateTimeOffset(
            DateTime.SpecifyKind(sessionEndLocal, DateTimeKind.Unspecified),
            ist.GetUtcOffset(sessionEndLocal))
            ? new DateTimeOffset(
                DateTime.SpecifyKind(sessionEndLocal, DateTimeKind.Unspecified),
                ist.GetUtcOffset(sessionEndLocal))
            : nowIst;

        var lookbackDays = depth switch
        {
            ChartLoadDepth.Fast => mapped switch
            {
                "minute" => 1,
                "5minute" => 2,
                _ => 2,
            },
            ChartLoadDepth.Mid => 6,
            _ => mapped switch
            {
                "minute" => 2,
                "5minute" => 12,
                _ => 12,
            },
        };
        var fromLocal = nowIst.Date.AddDays(-lookbackDays).AddHours(9).AddMinutes(15);
        var fromIst = new DateTimeOffset(
            DateTime.SpecifyKind(fromLocal, DateTimeKind.Unspecified),
            ist.GetUtcOffset(fromLocal));
        return (fromIst, toIst);
    }

    private ChartDebugMappingDto BuildChartDebugMapping(string name, string mapped, DateTimeOffset fromIst, DateTimeOffset toIst)
    {
        string? segment = null;
        string? instrument = null;
        int? securityId = null;
        string? apiInterval = null;
        string? symbolNote = null;

        if (DhanIndexMap.TryGetSecurityId(name, out var id))
        {
            segment = DhanIndexMap.Segment;
            instrument = "INDEX";
            securityId = id;
            apiInterval = DhanIndexMap.MapInterval(mapped);
            symbolNote = name.Equals("SENSEX", StringComparison.OrdinalIgnoreCase)
                ? "SENSEX → Dhan IDX_I (INDEX) securityId 51, not BSE:SENSEX equity scrip"
                : $"{name} → Dhan {segment} securityId {id}";
        }
        else if (_dhan?.CanLoadCharts(name) == true)
        {
            segment = "NSE_EQ";
            instrument = "EQUITY";
            if (_dhan.TryGetEquitySecurityIdForBoard(name, out var eqId))
            {
                securityId = eqId;
            }
            apiInterval = DhanIndexMap.MapInterval(mapped);
            symbolNote = $"{name} → Dhan NSE_EQ equity";
        }

        return new ChartDebugMappingDto(
            RequestSymbol: name,
            BoardSymbol: name.ToUpperInvariant(),
            DhanSegment: segment,
            DhanInstrumentType: instrument,
            DhanSecurityId: securityId,
            RequestInterval: mapped,
            TwbMappedInterval: mapped,
            DhanApiIntervalMinutes: apiInterval,
            FromIst: fromIst.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ToIst: toIst.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            IstSessionDate: ChartSessionMerger.IstToday().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            TimezoneNote: "Bar.Time = Unix seconds (UTC). Display IST = UTC+5:30.",
            SymbolMappingNote: symbolNote);
    }

    private static ChartDebugPipelineStep DebugStep(string step, IReadOnlyList<ChartBar> bars)
    {
        return new ChartDebugPipelineStep(
            step,
            DateTimeOffset.UtcNow,
            bars.Count,
            bars.Count > 0 ? DebugOhlc(bars[0]) : null,
            bars.Count > 0 ? DebugOhlc(bars[^1]) : null);
    }

    private static ChartDebugOhlcDto DebugOhlc(ChartBar bar)
    {
        var ist = IndiaStandardTime.Zone;
        var t = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(bar.Time), ist);
        return new ChartDebugOhlcDto(
            bar.Time,
            bar.Open,
            bar.High,
            bar.Low,
            bar.Close,
            t.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }

    private static List<ChartBar> SimulateClientResolveChartCandlesForApply(
        IReadOnlyList<ChartBar> apiCandles,
        ChartSource chartSource)
    {
        var dhanFaithful = chartSource == ChartSource.Dhan;
        var merged = apiCandles.ToList();
        if (dhanFaithful)
        {
            return merged
                .Where(c => c.Open > 0 && c.High >= c.Low)
                .OrderBy(c => c.Time)
                .ToList();
        }

        return merged
            .Where(c => c.Open > 0 && c.High >= c.Low)
            .OrderBy(c => c.Time)
            .GroupBy(c => c.Time)
            .Select(g => g.Last())
            .ToList();
    }

    private static List<ChartBar> SimulateClientSetData(IReadOnlyList<ChartBar> candles)
    {
        var sorted = candles
            .Where(c => c.Open > 0 && c.High >= c.Low && c.Time > 0)
            .OrderBy(c => c.Time)
            .ToList();
        var outBars = new List<ChartBar>(sorted.Count);
        foreach (var candle in sorted)
        {
            if (outBars.Count > 0 && outBars[^1].Time == candle.Time)
            {
                outBars[^1] = candle;
            }
            else
            {
                outBars.Add(candle);
            }
        }

        return outBars;
    }

    private static ChartDebugDivergenceDto CompareDebugBarsToDhanRest(
        IReadOnlyList<ChartBar> dhanRest,
        IReadOnlyList<ChartBar> setDataBars)
    {
        if (dhanRest.Count == 0)
        {
            return new ChartDebugDivergenceDto(
                false,
                null,
                null,
                null,
                null,
                null,
                "Dhan REST returned no bars (credentials off or rate limit).");
        }

        var dMap = dhanRest.GroupBy(b => b.Time).ToDictionary(g => g.Key, g => g.Last());
        var sMap = setDataBars.GroupBy(b => b.Time).ToDictionary(g => g.Key, g => g.Last());
        var overlap = dMap.Keys.Intersect(sMap.Keys).OrderBy(k => k).ToList();

        for (var i = 0; i < overlap.Count; i++)
        {
            var t = overlap[i];
            var d = dMap[t];
            var s = sMap[t];
            if (Math.Abs(d.Open - s.Open) > 0.05m
                || Math.Abs(d.High - s.High) > 0.05m
                || Math.Abs(d.Low - s.Low) > 0.05m
                || Math.Abs(d.Close - s.Close) > 0.05m)
            {
                return new ChartDebugDivergenceDto(
                    false,
                    i,
                    t,
                    DebugOhlc(d).TimeIst,
                    DebugOhlc(d),
                    DebugOhlc(s),
                    "OHLC mismatch on shared timestamp.");
            }
        }

        if (dMap.Count != sMap.Count)
        {
            return new ChartDebugDivergenceDto(
                overlap.Count > 0 && dMap.Count == sMap.Count,
                null,
                null,
                null,
                null,
                null,
                $"Bar count differs: Dhan REST={dMap.Count}, setData={sMap.Count}, overlap={overlap.Count}.");
        }

        return new ChartDebugDivergenceDto(true, null, null, null, null, null, null);
    }

    private static LiveSymbolState ToSymbolState(LiveSymbol s) =>
        new(
            s.Name,
            s.Last,
            s.TodayOpen,
            s.YesterdayHigh,
            s.YesterdayLow,
            s.PreviousClose,
            s.InstrumentToken,
            s.DataTimestamp,
            s.HistoryLoaded,
            s.Candles);

    private sealed class LiveSymbol
    {
        public required string Name { get; init; }
        public decimal HighTwoDaysAgo { get; set; }
        public decimal LowTwoDaysAgo { get; set; }
        public decimal YesterdayHigh { get; set; }
        public decimal YesterdayLow { get; set; }
        public decimal TodayOpen { get; set; }
        public decimal PreviousClose { get; set; }
        public decimal Last { get; set; }
        public int InstrumentToken { get; set; }
        public string Exchange { get; set; } = "NSE";
        public decimal? Bid { get; set; }
        public decimal? Ask { get; set; }
        public long? Volume { get; set; }
        public long? OpenInterest { get; set; }
        public DateTimeOffset? DataTimestamp { get; set; }
        public bool HistoryLoaded { get; set; }
        public bool ZonesVerified { get; set; }
        public string? ZoneSource { get; set; }
        public string? ZoneFailReason { get; set; }
        public string? ZoneOracleSymbol { get; set; }
        public DateOnly VerifiedTradeDate { get; set; }
        public List<DayCandle> Candles { get; set; } = [];
        public decimal B2 => NiftyZoneFormula.B2(HighTwoDaysAgo, YesterdayHigh);
        public decimal S2 => NiftyZoneFormula.S2(LowTwoDaysAgo, YesterdayLow);
    }
}
