using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using TradeWithBeast.Services;

namespace TradeWithBeast.Broker;

/// <summary>
/// Read-only DhanHQ market data for index charts and LTP (reference feed).
/// API reference: https://docs.dhanhq.co/api/v2/ (Data API — market quote, historical, live feed).
/// </summary>
public sealed class DhanReferenceFeed
{
    private readonly HttpClient _http;
    private readonly DhanOptions _options;
    private readonly DhanScripMaster _scrip;
    private readonly ILogger<DhanReferenceFeed> _log;
    private readonly object _cacheGate = new();
    private Dictionary<string, QuoteSnap> _cachedQuotes = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _cachedAt = DateTimeOffset.MinValue;
    private DateTimeOffset _lastSuccessfulPoll = DateTimeOffset.MinValue;
    private string? _lastChartsApiError;
    private DateTimeOffset _chartRateLimitedUntil = DateTimeOffset.MinValue;
    private DateTimeOffset _lastChartHttpUtc = DateTimeOffset.MinValue;
    private readonly SemaphoreSlim _chartHttpGate = new(1, 1);
    private readonly SemaphoreSlim _dailyChartHttpGate = new(1, 1);
    private DateTimeOffset _lastDailyChartHttpUtc = DateTimeOffset.MinValue;
    private readonly Dictionary<string, (DateTimeOffset SavedAt, List<DayCandle> Candles)> _chartResponseCache = new(StringComparer.Ordinal);

    private static readonly TimeSpan ChartHttpGap = TimeSpan.FromMilliseconds(2800);
    private static readonly TimeSpan ChartCacheTtl = TimeSpan.FromSeconds(55);
    private static readonly TimeSpan ChartRateLimitCooldown = TimeSpan.FromMinutes(3);

    public bool IsChartsRateLimited() => IsChartRateLimited();

    public string? LastChartsApiError => _lastChartsApiError;

    public DhanReferenceFeed(
        IHttpClientFactory httpFactory,
        DhanOptions options,
        DhanScripMaster scrip,
        ILogger<DhanReferenceFeed> log)
    {
        _options = options;
        _scrip = scrip;
        _log = log;
        _http = httpFactory.CreateClient("dhan");
        var baseUrl = string.IsNullOrWhiteSpace(options.RestBaseUrl)
            ? "https://api.dhan.co/v2"
            : options.RestBaseUrl.TrimEnd('/');
        _http.BaseAddress = new Uri(baseUrl + "/");
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public bool IsActive =>
        _options.Enabled
        && (_options.UseForIndexCharts
            || _options.UseForIndexLtp
            || _options.UseForEquityCharts
            || _options.UseForEquityLtp
            || _options.UseForDerivativesCharts
            || _options.UseForDerivativesLtp)
        && !string.IsNullOrWhiteSpace(_options.ClientId)
        && !string.IsNullOrWhiteSpace(_options.AccessToken);

    public bool PreferDhanForDisplay => _options.Enabled && _options.PreferDhanForDisplay && HasCredentials;

    public bool UseForIndexCharts => _options.Enabled && _options.UseForIndexCharts && HasCredentials;
    public bool UseForIndexLtp => _options.Enabled && _options.UseForIndexLtp && HasCredentials;
    public bool UseForEquityCharts => _options.Enabled && _options.UseForEquityCharts && HasCredentials;
    public bool UseForEquityLtp => _options.Enabled && _options.UseForEquityLtp && HasCredentials;
    public bool UseForDerivativesCharts => _options.Enabled && _options.UseForDerivativesCharts && HasCredentials;
    public bool UseForDerivativesLtp => _options.Enabled && _options.UseForDerivativesLtp && HasCredentials;

    public bool IsLtpFeedHealthy =>
        _lastSuccessfulPoll > DateTimeOffset.UtcNow.AddSeconds(-Math.Clamp(_options.QuoteStaleSeconds, 3, 120));

    public void NoteWebSocketQuoteActivity() => _lastSuccessfulPoll = DateTimeOffset.UtcNow;

    private bool HasCredentials =>
        !string.IsNullOrWhiteSpace(_options.ClientId) && !string.IsNullOrWhiteSpace(_options.AccessToken);

    public bool UseWebSocketLtp =>
        _options.Enabled && HasCredentials && (_options.UseForIndexLtp || _options.UseForEquityLtp);

    public bool TryBuildMarketFeedWebSocketUri(out Uri uri)
    {
        if (!HasCredentials)
        {
            uri = default!;
            return false;
        }

        var token = Uri.EscapeDataString(_options.AccessToken.Trim());
        var client = Uri.EscapeDataString(_options.ClientId.Trim());
        uri = new Uri($"wss://api-feed.dhan.co?version=2&token={token}&clientId={client}&authType=2");
        return true;
    }

    public bool TryResolveBoardNameFromSecurityId(int securityId, out string boardName)
    {
        if (DhanIndexMap.TryGetBoardName(securityId, out boardName!))
        {
            return true;
        }

        return _scrip.TryGetEquitySymbolBySecurityId(securityId, out boardName!);
    }

    public IReadOnlyList<DhanFeedInstrument> BuildWebSocketInstrumentList(IEnumerable<string> boardEquitySymbols)
    {
        var list = new List<DhanFeedInstrument>();
        foreach (var id in DhanIndexMap.AllSecurityIds())
        {
            list.Add(new DhanFeedInstrument(DhanIndexMap.Segment, id.ToString(CultureInfo.InvariantCulture)));
        }

        foreach (var sym in boardEquitySymbols)
        {
            if (IndexUniverse.IsIndex(sym) || !_scrip.TryGetEquitySecurityId(sym, out var securityId) || securityId <= 0)
            {
                continue;
            }

            list.Add(new DhanFeedInstrument("NSE_EQ", securityId.ToString(CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public bool CanLoadCharts(string boardName)
    {
        if (!HasCredentials || !_options.Enabled)
        {
            return false;
        }

        if (DhanIndexMap.IsSupportedIndex(boardName))
        {
            return UseForIndexCharts;
        }

        return UseForEquityCharts && _scrip.TryGetEquitySecurityId(boardName, out _);
    }

    public bool TryGetEquitySecurityIdForBoard(string boardName, out int securityId) =>
        _scrip.TryGetEquitySecurityId(boardName, out securityId);

    public bool PreferDhanLtpFor(string boardName)
    {
        if (!HasCredentials || !_options.Enabled)
        {
            return false;
        }

        if (!PreferDhanForDisplay && !IsLtpFeedHealthy)
        {
            return false;
        }

        if (DhanIndexMap.IsSupportedIndex(boardName))
        {
            return UseForIndexLtp;
        }

        return UseForEquityLtp && _scrip.TryGetEquitySecurityId(boardName, out _);
    }

    public bool CanLoadDerivatives(string tradingSymbol) =>
        UseForDerivativesCharts
        && _scrip.TryResolveFnoTradingSymbol([tradingSymbol], out _);

    public async Task<FundSummary?> GetFundSummaryAsync(CancellationToken ct)
    {
        if (!HasCredentials || !_options.Enabled)
        {
            return null;
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, "fundlimit");
        ApplyAuth(req);
        var root = await SendAsync(req, ct);
        if (root.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var data = root;
        if (root.TryGetProperty("data", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            data = wrapped;
        }

        static decimal Dec(JsonElement el, string name) =>
            el.TryGetProperty(name, out var v) && v.TryGetDecimal(out var d) ? d : 0m;

        var available = Dec(data, "availabelBalance");
        if (available <= 0)
        {
            available = Dec(data, "availableBalance");
        }

        var utilized = Dec(data, "utilizedAmount");
        if (utilized <= 0)
        {
            utilized = Dec(data, "amountUtilized");
        }

        if (available <= 0 && utilized <= 0)
        {
            return null;
        }

        return new FundSummary(available, available, utilized, 0, 0);
    }

    public bool TryGetCachedQuote(string boardName, out QuoteSnap quote)
    {
        lock (_cacheGate)
        {
            return _cachedQuotes.TryGetValue(boardName.Trim(), out quote!);
        }
    }

    public bool IsCachedBoardQuoteStale(string boardName)
    {
        if (!TryGetCachedQuote(boardName, out var quote) || quote.Last <= 0)
        {
            return true;
        }

        var ts = quote.Timestamp ?? _cachedAt;
        if (ts <= DateTimeOffset.MinValue)
        {
            return true;
        }

        var staleSeconds = Math.Clamp(_options.QuoteStaleSeconds, 3, 120);
        return (DateTimeOffset.UtcNow - ts).TotalSeconds > staleSeconds;
    }

    public IReadOnlyDictionary<string, QuoteSnap> CachedQuotesSnapshot()
    {
        lock (_cacheGate)
        {
            return new Dictionary<string, QuoteSnap>(_cachedQuotes, StringComparer.OrdinalIgnoreCase);
        }
    }

    public async Task RefreshMarketQuotesAsync(
        IReadOnlyList<string> equityBoardSymbols,
        IReadOnlyList<string> fnoTradingSymbols,
        CancellationToken ct)
    {
        if (!UseForIndexLtp && !UseForEquityLtp && !UseForDerivativesLtp)
        {
            return;
        }

        var (fnoNseIds, fnoBseIds, fnoIdToSymbol) = BuildFnoSecurityMap(fnoTradingSymbols);
        var equityBatches = BuildEquityPollBatches(equityBoardSymbols);
        if (equityBatches.Count == 0
            && !UseForIndexLtp
            && fnoIdToSymbol.Count == 0)
        {
            return;
        }

        if (equityBatches.Count == 0)
        {
            equityBatches.Add(([], new Dictionary<int, string>()));
        }

        var merged = new Dictionary<string, QuoteSnap>(StringComparer.OrdinalIgnoreCase);
        for (var batch = 0; batch < equityBatches.Count; batch++)
        {
            ct.ThrowIfCancellationRequested();
            var (eqIds, equityIdToBoard) = equityBatches[batch];
            var body = new Dictionary<string, List<int>>(StringComparer.Ordinal);
            var attachFno = batch == 0;

            if (UseForIndexLtp && batch == 0)
            {
                body[DhanIndexMap.Segment] = DhanIndexMap.AllSecurityIds().ToList();
            }

            if (UseForEquityLtp && eqIds.Count > 0)
            {
                body["NSE_EQ"] = eqIds;
            }

            if (attachFno && UseForDerivativesLtp)
            {
                AppendFnoBody(body, fnoNseIds, fnoBseIds);
            }

            if (body.Count == 0)
            {
                continue;
            }

            using var req = new HttpRequestMessage(HttpMethod.Post, "marketfeed/ohlc");
            ApplyAuth(req);
            req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
            var root = await SendAsync(req, ct);
            if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            if (body.ContainsKey(DhanIndexMap.Segment))
            {
                foreach (var kv in ParseSegmentQuotes(
                             data,
                             DhanIndexMap.Segment,
                             static id => DhanIndexMap.TryGetBoardName(id, out var n) ? n : null))
                {
                    merged[kv.Key] = kv.Value;
                }
            }

            if (body.ContainsKey("NSE_EQ"))
            {
                foreach (var kv in ParseSegmentQuotes(
                             data,
                             "NSE_EQ",
                             id => equityIdToBoard.TryGetValue(id, out var n) ? n : null))
                {
                    merged[kv.Key] = kv.Value;
                }
            }

            foreach (var segment in new[] { "NSE_FNO", "BSE_FNO" })
            {
                if (!body.ContainsKey(segment))
                {
                    continue;
                }

                foreach (var kv in ParseSegmentQuotes(
                             data,
                             segment,
                             id => fnoIdToSymbol.TryGetValue(id, out var n) ? n : null))
                {
                    merged[kv.Key] = kv.Value;
                }
            }

            if (batch + 1 < equityBatches.Count)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(1050), ct);
            }
        }

        if (merged.Count == 0)
        {
            return;
        }

        lock (_cacheGate)
        {
            foreach (var kv in merged)
            {
                _cachedQuotes[kv.Key] = kv.Value;
            }

            _cachedAt = DateTimeOffset.UtcNow;
        }

        _lastSuccessfulPoll = DateTimeOffset.UtcNow;
    }

    private List<(List<int> Ids, Dictionary<int, string> IdToBoard)> BuildEquityPollBatches(
        IReadOnlyList<string> equityBoardSymbols)
    {
        const int batchCap = 180;
        var batches = new List<(List<int>, Dictionary<int, string>)>();
        if (!UseForEquityLtp || equityBoardSymbols.Count == 0)
        {
            return batches;
        }

        List<int>? ids = null;
        Dictionary<int, string>? map = null;
        foreach (var symbol in equityBoardSymbols)
        {
            if (!_scrip.TryGetEquitySecurityId(symbol, out var eqId))
            {
                continue;
            }

            ids ??= [];
            map ??= new Dictionary<int, string>();
            if (ids.Contains(eqId))
            {
                continue;
            }

            if (ids.Count >= batchCap)
            {
                batches.Add((ids, map));
                ids = [];
                map = new Dictionary<int, string>();
            }

            ids.Add(eqId);
            map[eqId] = symbol.Trim().ToUpperInvariant();
        }

        if (ids is { Count: > 0 })
        {
            batches.Add((ids, map!));
        }

        return batches;
    }

    private (List<int> Nse, List<int> Bse, Dictionary<int, string> IdToSymbol) BuildFnoSecurityMap(
        IReadOnlyList<string> fnoTradingSymbols)
    {
        var fnoIdToSymbol = new Dictionary<int, string>();
        var nse = new List<int>();
        var bse = new List<int>();
        if (!UseForDerivativesLtp || fnoTradingSymbols.Count == 0)
        {
            return (nse, bse, fnoIdToSymbol);
        }

        foreach (var sym in fnoTradingSymbols.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (!_scrip.TryResolveFnoTradingSymbol([sym], out var fno))
            {
                continue;
            }

            if (fno.ExchangeSegment == "BSE_FNO")
            {
                if (bse.Count >= 40 || bse.Contains(fno.SecurityId))
                {
                    continue;
                }

                bse.Add(fno.SecurityId);
            }
            else
            {
                if (nse.Count >= 80 || nse.Contains(fno.SecurityId))
                {
                    continue;
                }

                nse.Add(fno.SecurityId);
            }

            fnoIdToSymbol[fno.SecurityId] = fno.TradingSymbol;
        }

        return (nse, bse, fnoIdToSymbol);
    }

    private static void AppendFnoBody(Dictionary<string, List<int>> body, List<int> nse, List<int> bse)
    {
        if (nse.Count > 0)
        {
            body["NSE_FNO"] = nse;
        }

        if (bse.Count > 0)
        {
            body["BSE_FNO"] = bse;
        }
    }

    public Task<IReadOnlyList<DayCandle>> GetIndexCandlesAsync(
        string boardName,
        string twbInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct) =>
        GetBoardCandlesAsync(boardName, twbInterval, fromIst, toIst, ct);

    /// <summary>
    /// Returns daily candles for <paramref name="boardName"/> only if already in the in-memory cache.
    /// Never makes a live HTTP call. Used for critical-path synthesis so we don't block on network.
    /// </summary>
    public List<DayCandle> TryGetCachedDailyCandles(string boardName)
    {
        if (!DhanIndexMap.TryGetSecurityId(boardName, out var securityId))
        {
            return [];
        }

        // Try any cached daily result for this security (use the broadest stored key).
        lock (_cacheGate)
        {
            var prefix = $"daily|{securityId}|IDX_I|INDEX|";
            var best = new List<DayCandle>();
            foreach (var kv in _chartResponseCache)
            {
                if (!kv.Key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                // Allow slightly stale data (up to 1 hour) since daily OHLC changes infrequently.
                var age = DateTimeOffset.UtcNow - kv.Value.SavedAt;
                if (age > TimeSpan.FromHours(1))
                {
                    continue;
                }

                if (kv.Value.Candles.Count > best.Count)
                {
                    best = kv.Value.Candles;
                }
            }

            return best;
        }
    }

    public async Task<IReadOnlyList<DayCandle>> GetBoardCandlesAsync(
        string boardName,
        string twbInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        string segment;
        string instrument;
        int securityId;
        if (DhanIndexMap.TryGetSecurityId(boardName, out securityId))
        {
            if (!UseForIndexCharts)
            {
                return [];
            }

            segment = DhanIndexMap.Segment;
            instrument = "INDEX";
        }
        else if (_scrip.TryGetEquitySecurityId(boardName, out securityId))
        {
            if (!UseForEquityCharts)
            {
                return [];
            }

            segment = "NSE_EQ";
            instrument = "EQUITY";
        }
        else
        {
            return [];
        }

        if (twbInterval == "day")
        {
            return await GetDailyCandlesAsync(securityId, segment, instrument, fromIst, toIst, ct);
        }

        var dhanInterval = DhanIndexMap.MapInterval(twbInterval);
        var isIndex = DhanIndexMap.TryGetSecurityId(boardName, out _);
        List<DayCandle> merged;
        if (isIndex)
        {
            var spanDays = Math.Clamp((int)Math.Ceiling((toIst - fromIst).TotalDays) + 1, 5, 15);
            merged = [];

            // Index intraday calls intentionally bypass the shared equity rate-limit cooldown.
            // Equity warm-up hammering Dhan must not starve NSE/BSE index charts of their
            // current trading-session data. Index calls are low-frequency (~4 symbols).

            if (!NseCashSession.IsLiveIntradayWindowNow())
            {
                merged = await LoadIntradayBySessionDaysAsync(
                    securityId,
                    segment,
                    instrument,
                    dhanInterval,
                    fromIst,
                    toIst,
                    ct,
                    maxDays: spanDays,
                    preferRecentSessions: true);
                if (merged.Count >= 8)
                {
                    DhanIntradayDiskCache.MergeSave(boardName, twbInterval, merged);
                    return merged;
                }

                var disk = DhanIntradayDiskCache.TryLoad(boardName, twbInterval);
                merged = MergeDayCandles(merged, disk);
                if (merged.Count >= 8)
                {
                    return merged;
                }

                return merged;
            }

            // ── Cache-first index live-market path ───────────────────────────────────────────
            // Loading the full requested date range on every live request causes multiple
            // sequential Dhan API calls (one per 5-day chunk) that together can take 15-50 s
            // (especially for BSE indices like SENSEX).  Strategy: serve previously-saved
            // history from disk and only fetch today's NEW session bars from the API (1 call,
            // usually <8 s).  Fall back to a full range load only when the disk cache is absent.
            var istCFLM = IndiaStandardTime.Zone;
            var nowIstCFLM = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, istCFLM);
            var diskCacheCFLM = DhanIntradayDiskCache.TryLoad(boardName, twbInterval, fromIst, toIst);
            if (diskCacheCFLM.Count >= 8)
            {
                // We have enough history. Only fetch today's intraday session (09:14 to now).
                var todayStartCFLM = new DateTimeOffset(
                    DateTime.SpecifyKind(
                        nowIstCFLM.Date.AddHours(9).AddMinutes(14),
                        DateTimeKind.Unspecified),
                    istCFLM.GetUtcOffset(nowIstCFLM.UtcDateTime));
                var todayBarsCFLM = await LoadIntradayRangeAsync(
                    securityId, segment, instrument, dhanInterval,
                    todayStartCFLM, toIst, ct);
                merged = todayBarsCFLM.Count > 0
                    ? MergeDayCandles(diskCacheCFLM, todayBarsCFLM)
                    : diskCacheCFLM;
            }
            else
            {
                // No usable disk cache — full range load.
                merged = await LoadIntradayRangeAsync(
                    securityId, segment, instrument, dhanInterval, fromIst, toIst, ct);
                if (merged.Count < 8 && !IsChartRateLimited())
                {
                    var sessions = await LoadIntradayBySessionDaysAsync(
                        securityId, segment, instrument, dhanInterval,
                        fromIst, toIst, ct, maxDays: spanDays, preferRecentSessions: true);
                    merged = MergeDayCandles(merged, sessions);
                }

                merged = await FillMissingIndexSessionsAsync(
                    securityId, segment, instrument, dhanInterval, fromIst, toIst, merged, ct);
            }

            if (merged.Count >= 8)
            {
                DhanIntradayDiskCache.MergeSave(boardName, twbInterval, merged);
            }
            else
            {
                var disk = DhanIntradayDiskCache.TryLoad(boardName, twbInterval, fromIst, toIst);
                if (disk.Count > merged.Count)
                {
                    merged = MergeDayCandles(disk, merged);
                }
            }
        }
        else
        {
            // ── Cache-first live-market path ──────────────────────────────────────────────────
            // During live market we still need historical bars from prior sessions.  Loading the
            // full requested date range fresh on every request causes multiple sequential Dhan
            // API calls (one per 5-day chunk) that together can take 30-50 s (e.g. SENSEX/BSE).
            // Strategy: serve previously-cached history from disk and only fetch today's NEW
            // bars from the API (1 call, usually <8 s).  Fall back to a full range load only
            // when the disk cache is absent or empty.
            var ist = IndiaStandardTime.Zone;
            var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
            var diskCached = DhanIntradayDiskCache.TryLoad(boardName, twbInterval, fromIst, toIst);
            if (diskCached.Count >= 8)
            {
                // We have enough history on disk.  Only request today's intraday session
                // (from 09:14 IST to avoid off-by-one on the first bar).
                var todaySessionStart = new DateTimeOffset(
                    DateTime.SpecifyKind(
                        nowIst.Date.AddHours(9).AddMinutes(14),
                        DateTimeKind.Unspecified),
                    ist.GetUtcOffset(nowIst.UtcDateTime));
                var todayBars = await LoadIntradayRangeAsync(
                    securityId, segment, instrument, dhanInterval,
                    todaySessionStart, toIst, ct);
                merged = todayBars.Count > 0
                    ? MergeDayCandles(diskCached, todayBars)
                    : diskCached;
            }
            else
            {
                // No usable disk cache — full range load, then save to disk for next time.
                merged = await LoadIntradayRangeAsync(securityId, segment, instrument, dhanInterval, fromIst, toIst, ct);
                var rangeHours = (toIst - fromIst).TotalHours;
                if (merged.Count == 0 && !IsChartRateLimited() && rangeHours > 18)
                {
                    merged = await LoadIntradayBySessionDaysAsync(
                        securityId,
                        segment,
                        instrument,
                        dhanInterval,
                        fromIst,
                        toIst,
                        ct,
                        maxDays: 3);
                }
            }

            if (merged.Count >= 8)
            {
                DhanIntradayDiskCache.MergeSave(boardName, twbInterval, merged);
            }
        }

        return merged;
    }

    public async Task<IReadOnlyList<DayCandle>> GetFnoCandlesAsync(
        DhanFnoInstrument fno,
        string twbInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        if (!UseForDerivativesCharts)
        {
            return [];
        }

        if (twbInterval == "day")
        {
            return await GetDailyCandlesAsync(fno.SecurityId, fno.ExchangeSegment, fno.Instrument, fromIst, toIst, ct);
        }

        var dhanInterval = DhanIndexMap.MapInterval(twbInterval);
        var merged = await LoadIntradayRangeAsync(
            fno.SecurityId,
            fno.ExchangeSegment,
            fno.Instrument,
            dhanInterval,
            fromIst,
            toIst,
            ct);
        if (merged.Count == 0 && !IsChartRateLimited())
        {
            merged = await LoadIntradayBySessionDaysAsync(
                fno.SecurityId,
                fno.ExchangeSegment,
                fno.Instrument,
                dhanInterval,
                fromIst,
                toIst,
                ct,
                maxDays: 3);
        }

        return merged;
    }

    public bool TryResolveOptionTradingSymbol(
        string underlying,
        DateTime expiry,
        decimal strike,
        string side,
        out DhanFnoInstrument fno,
        out string cacheKey)
    {
        fno = default;
        cacheKey = "";
        if (!UseForDerivativesCharts && !UseForDerivativesLtp)
        {
            return false;
        }

        var candidates = OptionSymbols.QuoteKeys(underlying, expiry, strike, side)
            .Select(k => k.Contains(':') ? k[(k.IndexOf(':') + 1)..] : k)
            .ToList();
        if (!_scrip.TryResolveFnoTradingSymbol(candidates, out fno))
        {
            return false;
        }

        cacheKey = fno.TradingSymbol;
        return true;
    }

    private static Dictionary<string, QuoteSnap> ParseSegmentQuotes(
        JsonElement data,
        string segmentName,
        Func<int, string?> boardNameForId)
    {
        var parsed = new Dictionary<string, QuoteSnap>(StringComparer.OrdinalIgnoreCase);
        if (!data.TryGetProperty(segmentName, out var segment) || segment.ValueKind != JsonValueKind.Object)
        {
            return parsed;
        }

        foreach (var prop in segment.EnumerateObject())
        {
            if (!int.TryParse(prop.Name, NumberStyles.Integer, CultureInfo.InvariantCulture, out var securityId))
            {
                continue;
            }

            var boardName = boardNameForId(securityId);
            if (string.IsNullOrWhiteSpace(boardName))
            {
                continue;
            }

            var node = prop.Value;
            var last = ReadDecimal(node, "last_price");
            if (last <= 0)
            {
                continue;
            }

            decimal open = 0;
            decimal close = 0;
            if (node.TryGetProperty("ohlc", out var ohlc) && ohlc.ValueKind == JsonValueKind.Object)
            {
                open = ReadDecimal(ohlc, "open");
                close = ReadDecimal(ohlc, "close");
            }

            parsed[boardName] = new QuoteSnap(
                securityId,
                last,
                open,
                close,
                segmentName,
                Timestamp: DateTimeOffset.UtcNow);
        }

        return parsed;
    }

    private async Task<List<DayCandle>> LoadIntradayRangeAsync(
        int securityId,
        string exchangeSegment,
        string instrument,
        string dhanInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        var merged = new Dictionary<long, DayCandle>();
        var cursor = fromIst;
        while (cursor < toIst)
        {
            var chunkEnd = cursor.AddDays(5);
            if (chunkEnd > toIst)
            {
                chunkEnd = toIst;
            }

            var chunk = await GetIntradayCandlesAsync(securityId, exchangeSegment, instrument, dhanInterval, cursor, chunkEnd, ct);
            foreach (var candle in chunk)
            {
                merged[candle.Time.ToUnixTimeSeconds()] = candle;
            }

            if (chunkEnd <= cursor)
            {
                break;
            }

            cursor = chunkEnd;
        }

        return merged.Values.OrderBy(c => c.Time).ToList();
    }

    private async Task<List<DayCandle>> LoadIntradayBySessionDaysAsync(
        int securityId,
        string exchangeSegment,
        string instrument,
        string dhanInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct,
        int maxDays = 12,
        bool preferRecentSessions = false)
    {
        var ist = IndiaStandardTime.Zone;
        var merged = new Dictionary<long, DayCandle>();
        var fromDay = TimeZoneInfo.ConvertTime(fromIst, ist).Date;
        var endDay = TimeZoneInfo.ConvertTime(toIst, ist).Date;
        var sessionDays = new List<DateTime>();
        if (preferRecentSessions)
        {
            for (var day = endDay; day >= fromDay; day = day.AddDays(-1))
            {
                if (NseCashSession.IsTradingDay(day))
                {
                    sessionDays.Add(day);
                }
            }

            sessionDays = sessionDays.Take(maxDays).ToList();
            sessionDays.Reverse();
        }
        else
        {
            for (var day = fromDay; day <= endDay; day = day.AddDays(1))
            {
                if (NseCashSession.IsTradingDay(day))
                {
                    sessionDays.Add(day);
                }
            }

            if (sessionDays.Count > maxDays)
            {
                sessionDays = sessionDays[^maxDays..];
            }
        }

        foreach (var day in sessionDays)
        {
            if (IsChartRateLimited())
            {
                break;
            }

            var open = day.AddHours(9).AddMinutes(15);
            var close = day.AddHours(15).AddMinutes(30);
            var sliceFrom = new DateTimeOffset(
                DateTime.SpecifyKind(open, DateTimeKind.Unspecified),
                ist.GetUtcOffset(open));
            var sliceTo = new DateTimeOffset(
                DateTime.SpecifyKind(close, DateTimeKind.Unspecified),
                ist.GetUtcOffset(close));
            if (day == TimeZoneInfo.ConvertTime(fromIst, ist).Date && sliceFrom < fromIst)
            {
                sliceFrom = fromIst;
            }

            if (day == endDay && toIst < sliceTo)
            {
                sliceTo = toIst;
            }

            if (sliceTo <= sliceFrom)
            {
                continue;
            }

            var chunk = await GetIntradayCandlesAsync(
                securityId,
                exchangeSegment,
                instrument,
                dhanInterval,
                sliceFrom,
                sliceTo,
                ct);
            foreach (var candle in chunk)
            {
                merged[candle.Time.ToUnixTimeSeconds()] = candle;
            }
        }

        return merged.Values.OrderBy(c => c.Time).ToList();
    }

    private async Task<List<DayCandle>> FillMissingIndexSessionsAsync(
        int securityId,
        string exchangeSegment,
        string instrument,
        string dhanInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        List<DayCandle> merged,
        CancellationToken ct)
    {
        var ist = IndiaStandardTime.Zone;
        var map = merged.ToDictionary(c => c.Time.ToUnixTimeSeconds(), c => c);
        var fromDay = TimeZoneInfo.ConvertTime(fromIst, ist).Date;
        var endDay = TimeZoneInfo.ConvertTime(toIst, ist).Date;
        var minBarsPerSession = string.Equals(dhanInterval, "1", StringComparison.Ordinal) ? 30 : 8;
        var sparseDays = new List<DateTime>();
        for (var day = fromDay; day <= endDay; day = day.AddDays(1))
        {
            if (!NseCashSession.IsTradingDay(day))
            {
                continue;
            }

            var dateOnly = DateOnly.FromDateTime(day);
            var have = map.Values.Count(c =>
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist).Date) == dateOnly);
            if (have < minBarsPerSession)
            {
                sparseDays.Add(day);
            }
        }

        sparseDays.Sort((a, b) => b.CompareTo(a));
        var filled = 0;
        foreach (var day in sparseDays)
        {
            if (filled >= 4)
            {
                break;
            }

            var dateOnly = DateOnly.FromDateTime(day);
            var have = map.Values.Count(c =>
                DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(c.Time, ist).Date) == dateOnly);
            if (have >= minBarsPerSession)
            {
                continue;
            }

            if (IsChartRateLimited())
            {
                break;
            }

            var open = day.AddHours(9).AddMinutes(15);
            var close = day.AddHours(15).AddMinutes(30);
            var sliceFrom = new DateTimeOffset(
                DateTime.SpecifyKind(open, DateTimeKind.Unspecified),
                ist.GetUtcOffset(open));
            var sliceTo = day == endDay && toIst < new DateTimeOffset(
                DateTime.SpecifyKind(close, DateTimeKind.Unspecified),
                ist.GetUtcOffset(close))
                ? toIst
                : new DateTimeOffset(
                    DateTime.SpecifyKind(close, DateTimeKind.Unspecified),
                    ist.GetUtcOffset(close));
            var chunk = await GetIntradayCandlesAsync(
                securityId,
                exchangeSegment,
                instrument,
                dhanInterval,
                sliceFrom,
                sliceTo,
                ct);
            foreach (var candle in chunk)
            {
                map[candle.Time.ToUnixTimeSeconds()] = candle;
            }

            if (chunk.Count > 0)
            {
                filled++;
                _log.LogInformation(
                    "Dhan index gap-fill {Day:yyyy-MM-dd}: {Bars} bars (had {Had}).",
                    day,
                    chunk.Count,
                    have);
            }
        }

        return map.Values.OrderBy(c => c.Time).ToList();
    }

    private async Task<IReadOnlyList<DayCandle>> GetIntradayCandlesAsync(
        int securityId,
        string exchangeSegment,
        string instrument,
        string dhanInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        var ist = IndiaStandardTime.Zone;
        var fromLocal = TimeZoneInfo.ConvertTime(fromIst, ist);
        var toLocal = TimeZoneInfo.ConvertTime(toIst, ist).AddMinutes(1);
        if (!int.TryParse(dhanInterval, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intervalMinutes))
        {
            intervalMinutes = 5;
        }

        var fromDate = fromLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var toDate = toLocal.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var cacheKey = $"intra|{securityId}|{exchangeSegment}|{instrument}|{intervalMinutes}|{fromDate}|{toDate}";
        if (TryReadChartCache(cacheKey, out var cached))
        {
            return cached;
        }

        // Index instruments (IDX_I / INDEX) are low-frequency and critical for today's intraday data.
        // Do NOT block them on the shared equity rate-limit cooldown — equity warm-up requests
        // that trigger a 429 must not starve NSE/BSE index charts of their current session bars.
        var isIndexInstrument = string.Equals(instrument, "INDEX", StringComparison.OrdinalIgnoreCase)
                             || string.Equals(exchangeSegment, "IDX_I", StringComparison.OrdinalIgnoreCase);

        if (!isIndexInstrument && IsChartRateLimited())
        {
            if (TryReadChartCache(cacheKey, out var stale, allowStale: true))
            {
                _log.LogDebug("Dhan chart rate-limited; serving stale cache ({Bars} bars) for {Key}", stale.Count, cacheKey);
                return stale;
            }

            _log.LogDebug("Dhan chart call skipped (rate-limit cooldown active) for {Key}", cacheKey);
            return [];
        }

        var body = new Dictionary<string, object>
        {
            ["securityId"] = securityId.ToString(CultureInfo.InvariantCulture),
            ["exchangeSegment"] = exchangeSegment,
            ["instrument"] = instrument,
            ["interval"] = intervalMinutes,
            ["oi"] = false,
            ["fromDate"] = fromDate,
            ["toDate"] = toDate,
        };

        using var req = new HttpRequestMessage(HttpMethod.Post, "charts/intraday");
        ApplyAuth(req);
        req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var root = await SendChartAsync(req, ct);
        var parsed = ParseCandleArrays(root);
        if (parsed.Count > 0)
        {
            _chartRateLimitedUntil = DateTimeOffset.MinValue;
        }

        SaveChartCache(cacheKey, parsed);
        _log.LogDebug(
            "Dhan charts/intraday {Segment}/{Id} interval={Interval}m {From}–{To} => {Bars} bar(s)",
            exchangeSegment,
            securityId,
            intervalMinutes,
            fromDate,
            toDate,
            parsed.Count);
        return parsed;
    }

    private async Task<IReadOnlyList<DayCandle>> GetDailyCandlesAsync(
        int securityId,
        string exchangeSegment,
        string instrument,
        DateTimeOffset fromIst,
        DateTimeOffset toIst,
        CancellationToken ct)
    {
        var ist = IndiaStandardTime.Zone;
        var fromLocal = TimeZoneInfo.ConvertTime(fromIst, ist).Date;
        var toLocal = TimeZoneInfo.ConvertTime(toIst, ist).Date;
        var body = new Dictionary<string, object>
        {
            ["securityId"] = securityId.ToString(CultureInfo.InvariantCulture),
            ["exchangeSegment"] = exchangeSegment,
            ["instrument"] = instrument,
            ["expiryCode"] = 0,
            ["oi"] = false,
            ["fromDate"] = fromLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["toDate"] = toLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        };

        var fromDate = fromLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var toDate = toLocal.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var cacheKey = $"daily|{securityId}|{exchangeSegment}|{instrument}|{fromDate}|{toDate}";
        if (TryReadChartCache(cacheKey, out var cached))
        {
            _log.LogDebug("Dhan daily chart cache hit: {Key} ({Bars} bars)", cacheKey, cached.Count);
            return cached;
        }

        // Note: daily charts use charts/historical which has its own rate-limit budget
        // separate from charts/intraday. We allow the call to proceed even when the
        // intraday rate-limit flag is set, so zone/synthesis paths always get daily OHLC.
        body["fromDate"] = fromDate;
        body["toDate"] = toDate;

        using var req = new HttpRequestMessage(HttpMethod.Post, "charts/historical");
        ApplyAuth(req);
        req.Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json");
        var root = await SendDailyChartAsync(req, ct);
        var parsed = ParseCandleArrays(root);
        SaveChartCache(cacheKey, parsed);
        return parsed;
    }

    internal static List<DayCandle> ParseCandleArrays(JsonElement root)
    {
        if (root.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
        {
            return [];
        }

        var data = root;
        if (root.TryGetProperty("data", out var wrapped) && wrapped.ValueKind == JsonValueKind.Object)
        {
            data = wrapped;
        }

        if (!TryGetArray(data, "timestamp", out var timestamps)
            && !TryGetArray(data, "timestamps", out timestamps)
            && !TryGetArray(data, "start_Time", out timestamps)
            && !TryGetArray(data, "startTime", out timestamps)
            && !TryGetArray(data, "datetime", out timestamps)
            && !TryGetArray(data, "date", out timestamps))
        {
            return [];
        }

        if (!TryGetArray(data, "open", out var opens)
            || !TryGetArray(data, "high", out var highs)
            || !TryGetArray(data, "low", out var lows)
            || !TryGetArray(data, "close", out var closes))
        {
            return [];
        }
        var count = timestamps.GetArrayLength();
        var ist = IndiaStandardTime.Zone;
        var candles = new List<DayCandle>(count);
        for (var i = 0; i < count; i++)
        {
            long epoch;
            if (timestamps[i].TryGetInt64(out var epochLong))
            {
                epoch = epochLong;
            }
            else if (timestamps[i].TryGetDouble(out var epochDouble))
            {
                // Dhan sometimes returns timestamps as floats in scientific notation (e.g. 1.7932122E9)
                epoch = (long)epochDouble;
            }
            else
            {
                continue;
            }

            if (epoch > 10_000_000_000L)
            {
                epoch /= 1000;
            }

            var time = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeSeconds(epoch), ist);
            candles.Add(new DayCandle(
                time,
                ToDec(opens[i]),
                ToDec(highs[i]),
                ToDec(lows[i]),
                ToDec(closes[i])));
        }

        return candles.OrderBy(c => c.Time).ToList();
    }

    private static bool TryGetArray(JsonElement obj, string name, out JsonElement array)
    {
        if (obj.TryGetProperty(name, out array) && array.ValueKind == JsonValueKind.Array)
        {
            return true;
        }

        foreach (var prop in obj.EnumerateObject())
        {
            if (!string.Equals(prop.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (prop.Value.ValueKind == JsonValueKind.Array)
            {
                array = prop.Value;
                return true;
            }
        }

        array = default;
        return false;
    }

    private void ApplyAuth(HttpRequestMessage req)
    {
        req.Headers.TryAddWithoutValidation("access-token", _options.AccessToken.Trim());
        req.Headers.TryAddWithoutValidation("client-id", _options.ClientId.Trim());
    }

    private bool IsChartRateLimited() => _chartRateLimitedUntil > DateTimeOffset.UtcNow;

    private static List<DayCandle> MergeDayCandles(
        IReadOnlyList<DayCandle> a,
        IReadOnlyList<DayCandle> b)
    {
        var map = new Dictionary<long, DayCandle>();
        foreach (var c in a)
        {
            map[c.Time.ToUnixTimeSeconds()] = c;
        }

        foreach (var c in b)
        {
            map[c.Time.ToUnixTimeSeconds()] = c;
        }

        return map.Values.OrderBy(c => c.Time).ToList();
    }

    private List<DayCandle> CollectStaleIntradaySlices(
        int securityId,
        string exchangeSegment,
        string instrument,
        string dhanInterval,
        DateTimeOffset fromIst,
        DateTimeOffset toIst)
    {
        if (!int.TryParse(dhanInterval, NumberStyles.Integer, CultureInfo.InvariantCulture, out var intervalMinutes))
        {
            intervalMinutes = 5;
        }

        var prefix = $"intra|{securityId}|{exchangeSegment}|{instrument}|{intervalMinutes}|";
        var fromUnix = fromIst.ToUnixTimeSeconds();
        var toUnix = toIst.ToUnixTimeSeconds();
        var merged = new Dictionary<long, DayCandle>();
        lock (_cacheGate)
        {
            foreach (var (key, entry) in _chartResponseCache)
            {
                if (!key.StartsWith(prefix, StringComparison.Ordinal))
                {
                    continue;
                }

                var age = DateTimeOffset.UtcNow - entry.SavedAt;
                if (age > TimeSpan.FromHours(72))
                {
                    continue;
                }

                foreach (var candle in entry.Candles)
                {
                    var unix = candle.Time.ToUnixTimeSeconds();
                    if (unix >= fromUnix && unix <= toUnix)
                    {
                        merged[unix] = candle;
                    }
                }
            }
        }

        return merged.Values.OrderBy(c => c.Time).ToList();
    }

    private bool TryReadChartCache(string key, out List<DayCandle> candles, bool allowStale = false)
    {
        lock (_cacheGate)
        {
            if (_chartResponseCache.TryGetValue(key, out var entry))
            {
                var age = DateTimeOffset.UtcNow - entry.SavedAt;
                if (age < ChartCacheTtl || (allowStale && age < TimeSpan.FromHours(6) && entry.Candles.Count >= 8))
                {
                    candles = entry.Candles;
                    return true;
                }
            }
        }

        candles = [];
        return false;
    }

    private void SaveChartCache(string key, IReadOnlyList<DayCandle> candles)
    {
        if (candles.Count == 0)
        {
            return;
        }

        lock (_cacheGate)
        {
            _chartResponseCache[key] = (DateTimeOffset.UtcNow, candles.ToList());
            if (_chartResponseCache.Count > 96)
            {
                var stale = _chartResponseCache
                    .Where(kv => DateTimeOffset.UtcNow - kv.Value.SavedAt > ChartCacheTtl)
                    .Select(kv => kv.Key)
                    .Take(32)
                    .ToList();
                foreach (var k in stale)
                {
                    _chartResponseCache.Remove(k);
                }
            }
        }
    }

    private async Task<JsonElement> SendChartAsync(HttpRequestMessage req, CancellationToken ct)
    {
        await _chartHttpGate.WaitAsync(ct);
        try
        {
            var wait = _lastChartHttpUtc + ChartHttpGap - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, ct);
            }

            _lastChartHttpUtc = DateTimeOffset.UtcNow;
            return await SendAsync(req, ct);
        }
        finally
        {
            _chartHttpGate.Release();
        }
    }

    private async Task<JsonElement> SendDailyChartAsync(HttpRequestMessage req, CancellationToken ct)
    {
        await _dailyChartHttpGate.WaitAsync(ct);
        try
        {
            var wait = _lastDailyChartHttpUtc + ChartHttpGap - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
            {
                await Task.Delay(wait, ct);
            }

            _lastDailyChartHttpUtc = DateTimeOffset.UtcNow;
            return await SendAsync(req, ct);
        }
        finally
        {
            _dailyChartHttpGate.Release();
        }
    }

    private async Task<JsonElement> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        using var res = await _http.SendAsync(req, ct);
        var text = await res.Content.ReadAsStringAsync(ct);
        if (!res.IsSuccessStatusCode)
        {
            _log.LogWarning("Dhan API {Status} on {Path}: {Body}", (int)res.StatusCode, req.RequestUri?.PathAndQuery, Truncate(text, 240));
            RememberChartsError(text);
            LogDhanErrorBody(text);
            return default;
        }

        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement.Clone();
            if (HasDhanErrorPayload(root))
            {
                RememberChartsError(text);
                LogDhanErrorBody(text);
                return default;
            }

            if (root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("status", out var status)
                && status.ValueKind == JsonValueKind.String
                && !string.Equals(status.GetString(), "success", StringComparison.OrdinalIgnoreCase))
            {
                var detail = root.TryGetProperty("data", out var data) ? data.ToString() : text;
                _log.LogWarning(
                    "Dhan API logical failure on {Path}: {Status} {Detail}",
                    req.RequestUri?.PathAndQuery,
                    status.GetString(),
                    Truncate(detail, 200));
                RememberChartsError(text);
                LogDhanErrorBody(text);
                return default;
            }

            if (req.RequestUri?.PathAndQuery?.Contains("charts", StringComparison.OrdinalIgnoreCase) == true
                && !ParseCandleArrays(root).Any()
                && root.TryGetProperty("remarks", out var remarks)
                && remarks.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(remarks.GetString()))
            {
                RememberChartsError(remarks.GetString()!);
            }

            return root;
        }
        catch (JsonException ex)
        {
            _log.LogWarning(ex, "Dhan JSON parse failed");
            return default;
        }
    }

    private static decimal ReadDecimal(JsonElement node, string name) =>
        node.TryGetProperty(name, out var prop) && prop.TryGetDecimal(out var v) ? v : 0m;

    private static decimal ToDec(JsonElement el) => el.TryGetDecimal(out var v) ? v : 0m;

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..max] + "…";

    private void RememberChartsError(string text)
    {
        _lastChartsApiError = Truncate(text.ReplaceLineEndings(" "), 320);
        if (text.Contains("DH-904", StringComparison.Ordinal)
            || text.Contains("Rate_Limit", StringComparison.OrdinalIgnoreCase)
            || text.Contains("\"805\"", StringComparison.Ordinal))
        {
            _chartRateLimitedUntil = DateTimeOffset.UtcNow.Add(ChartRateLimitCooldown);

            _log.LogWarning("Dhan chart API rate limited; backing off for {Seconds}s.", ChartRateLimitCooldown.TotalSeconds);
        }
    }

    private static bool HasDhanErrorPayload(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return false;
        }

        if (root.TryGetProperty("errorCode", out var code) && code.ValueKind == JsonValueKind.String)
        {
            return !string.IsNullOrWhiteSpace(code.GetString());
        }

        if (root.TryGetProperty("error_code", out code) && code.ValueKind == JsonValueKind.String)
        {
            return !string.IsNullOrWhiteSpace(code.GetString());
        }

        return root.TryGetProperty("errorType", out var type)
            && type.ValueKind == JsonValueKind.String
            && !string.IsNullOrWhiteSpace(type.GetString());
    }

    private void LogDhanErrorBody(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;
            var code = root.TryGetProperty("errorCode", out var c1) ? c1.GetString()
                : root.TryGetProperty("error_code", out var c2) ? c2.GetString()
                : null;
            var message = root.TryGetProperty("errorMessage", out var m1) ? m1.GetString()
                : root.TryGetProperty("error_message", out var m2) ? m2.GetString()
                : root.TryGetProperty("remarks", out var m3) ? m3.GetString()
                : null;
            if (!string.IsNullOrWhiteSpace(code) || !string.IsNullOrWhiteSpace(message))
            {
                _log.LogWarning("Dhan API error {Code}: {Message}", code ?? "?", Truncate(message ?? "", 180));
            }
        }
        catch (JsonException)
        {
            // ignore non-JSON bodies
        }
    }
}