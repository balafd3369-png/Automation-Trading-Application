using TradeWithBeast.Services;

namespace TradeWithBeast.Broker;

/// <summary>Dhan-only <see cref="IBrokerMarketClient"/> — quotes, candles, and options without m.Stock.</summary>
public sealed class DhanBrokerMarketClient : IBrokerMarketClient
{
    private readonly DhanReferenceFeed _dhan;
    private readonly DhanScripMaster _scrip;

    public DhanBrokerMarketClient(DhanReferenceFeed dhan, DhanScripMaster scrip)
    {
        _dhan = dhan;
        _scrip = scrip;
    }

    public string ProviderId => BrokerIds.Dhan;

    public string DisplayName => "Dhan";

    public bool HasSession => _dhan.IsActive;

    public void ClearSession()
    {
    }

    public Task<IReadOnlyDictionary<string, QuoteSnap>> GetOhlcAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyDictionary<string, QuoteSnap>>(_dhan.CachedQuotesSnapshot());

    public Task<IReadOnlyDictionary<string, decimal>> GetLtpAsync(CancellationToken ct)
    {
        var map = _dhan.CachedQuotesSnapshot()
            .Where(kv => kv.Value.Last > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value.Last, StringComparer.OrdinalIgnoreCase);
        return Task.FromResult<IReadOnlyDictionary<string, decimal>>(map);
    }

    public async Task<IReadOnlyDictionary<string, decimal>> GetLtpForBoardNamesAsync(
        IReadOnlyList<string> boardNames,
        CancellationToken ct)
    {
        await _dhan.RefreshMarketQuotesAsync(boardNames, [], ct);

        var result = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var name in boardNames)
        {
            if (_dhan.TryGetCachedQuote(name, out var q) && q.Last > 0)
            {
                result[name] = q.Last;
            }
        }

        return result;
    }

    public async Task<QuoteSnap?> GetBoardQuoteAsync(string boardName, CancellationToken ct)
    {
        if (_dhan.TryGetCachedQuote(boardName, out var cached) && cached.Last > 0)
        {
            return cached;
        }

        await _dhan.RefreshMarketQuotesAsync([boardName], [], ct);
        return _dhan.TryGetCachedQuote(boardName, out cached) ? cached : null;
    }

    public async Task<OptionQuoteSnap?> GetOptionQuoteAsync(
        string underlying,
        DateTime expiry,
        decimal strike,
        string side,
        CancellationToken ct)
    {
        if (!_dhan.TryResolveOptionTradingSymbol(underlying, expiry, strike, side, out var fno, out var cacheKey))
        {
            return null;
        }

        if (!_dhan.TryGetCachedQuote(cacheKey, out var cached) || cached.Last <= 0)
        {
            await _dhan.RefreshMarketQuotesAsync([], [fno.TradingSymbol], ct);
            _dhan.TryGetCachedQuote(cacheKey, out cached);
        }

        if (cached.Last <= 0)
        {
            return null;
        }

        return new OptionQuoteSnap(
            fno.TradingSymbol,
            fno.SecurityId,
            cached.Last,
            cached.Open,
            cached.Close,
            fno.ExchangeSegment,
            Timestamp: cached.Timestamp ?? DateTimeOffset.UtcNow);
    }

    public async Task<IReadOnlyList<OptionMarketQuote>> GetOptionQuotesAsync(
        IReadOnlyList<OptionQuoteRequest> contracts,
        CancellationToken ct)
    {
        var symbols = new List<string>();
        var meta = new List<(OptionQuoteRequest req, string cacheKey, DhanFnoInstrument fno)>();
        foreach (var contract in contracts)
        {
            if (!_dhan.TryResolveOptionTradingSymbol(
                    contract.Underlying,
                    contract.Expiry,
                    contract.Strike,
                    contract.Side,
                    out var fno,
                    out var cacheKey))
            {
                continue;
            }

            meta.Add((contract, cacheKey, fno));
            if (_dhan.IsCachedBoardQuoteStale(cacheKey))
            {
                symbols.Add(fno.TradingSymbol);
            }
        }

        if (symbols.Count > 0)
        {
            var distinct = symbols.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            await _dhan.RefreshMarketQuotesAsync([], distinct, ct);
        }

        var rows = new List<OptionMarketQuote>();
        foreach (var (contract, cacheKey, fno) in meta)
        {
            if (!_dhan.TryGetCachedQuote(cacheKey, out var q) || q.Last <= 0)
            {
                continue;
            }

            rows.Add(new OptionMarketQuote(
                contract.Strike,
                contract.Side,
                fno.TradingSymbol,
                q.Last,
                q.Open,
                q.Close,
                Timestamp: q.Timestamp));
        }

        return rows;
    }

    public Task<FundSummary?> GetFundSummaryAsync(CancellationToken ct) => _dhan.GetFundSummaryAsync(ct);

    public Task<IReadOnlyList<DayCandle>> GetDayCandlesAsync(string exchange, int instrumentToken, CancellationToken ct) =>
        GetCandlesAsync(exchange, instrumentToken, "day", ct);

    public Task<IReadOnlyList<DayCandle>> GetIntradayCandlesAsync(
        string exchange,
        int instrumentToken,
        string interval,
        CancellationToken ct) =>
        GetCandlesAsync(exchange, instrumentToken, interval, ct);

    public Task<IReadOnlyList<DayCandle>> GetCandlesAsync(string exchange, int instrumentToken, string interval, CancellationToken ct) =>
        GetCandlesAsync(exchange, instrumentToken, interval, null, null, ct);

    public async Task<IReadOnlyList<DayCandle>> GetCandlesAsync(
        string exchange,
        int instrumentToken,
        string interval,
        DateTimeOffset? fromIst,
        DateTimeOffset? toIst,
        CancellationToken ct)
    {
        var boardName = ResolveBoardName(instrumentToken, exchange);
        var ist = IndiaStandardTime.Zone;
        var nowIst = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ist);
        var to = toIst ?? nowIst;
        var from = fromIst ?? new DateTimeOffset(
            DateTime.SpecifyKind(nowIst.Date.AddDays(-5).AddHours(9).AddMinutes(15), DateTimeKind.Unspecified),
            ist.GetUtcOffset(nowIst));

        if (!string.IsNullOrWhiteSpace(boardName) && _dhan.CanLoadCharts(boardName))
        {
            return await _dhan.GetBoardCandlesAsync(boardName, interval, from, to, ct);
        }

        if (_scrip.TryGetFnoBySecurityId(instrumentToken, out var fno))
        {
            return await _dhan.GetFnoCandlesAsync(fno, interval, from, to, ct);
        }

        foreach (var kv in _scrip.EquityMapSnapshot())
        {
            if (kv.Value == instrumentToken)
            {
                return await _dhan.GetBoardCandlesAsync(kv.Key, interval, from, to, ct);
            }
        }

        return [];
    }

    private static string? ResolveBoardName(int instrumentToken, string? exchange)
    {
        if (DhanIndexMap.TryGetBoardName(instrumentToken, out var index))
        {
            return index;
        }

        return null;
    }
}