using System.Globalization;

namespace TradeWithBeast.Broker;

/// <summary>Maps NSE equity symbols to Dhan <c>securityId</c> (compact scrip master).</summary>
public sealed class DhanScripMaster
{
    private const string DefaultUrl = "https://images.dhan.co/api-data/api-scrip-master.csv";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(24);

    private readonly HttpClient _http;
    private readonly DhanOptions _options;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<DhanScripMaster> _log;
    private readonly object _gate = new();
    private Dictionary<string, int> _nseEquity = new(StringComparer.OrdinalIgnoreCase);
    private Dictionary<string, DhanFnoInstrument> _fnoByTradingSymbol = new(StringComparer.OrdinalIgnoreCase);
    private DateTimeOffset _loadedAt = DateTimeOffset.MinValue;
    private volatile int _downloadInFlight;

    public DhanScripMaster(
        IHttpClientFactory httpFactory,
        DhanOptions options,
        IWebHostEnvironment env,
        ILogger<DhanScripMaster> log)
    {
        _options = options;
        _env = env;
        _log = log;
        _http = httpFactory.CreateClient("dhan-scrip");
    }

    /// <summary>Loads equity + F&amp;O scrip master from disk or network (call early on startup).</summary>
    public void WarmUp() => EnsureLoaded();

    public bool TryGetEquitySecurityId(string boardSymbol, out int securityId)
    {
        securityId = 0;
        if (!_options.Enabled
            || (!_options.UseForEquityCharts && !_options.UseForEquityLtp && !_options.UseForDerivativesCharts))
        {
            return false;
        }

        if (IndexUniverse.IsIndex(boardSymbol) || DhanIndexMap.IsSupportedIndex(boardSymbol))
        {
            return false;
        }

        EnsureLoaded();
        lock (_gate)
        {
            var sym = boardSymbol.Trim();
            if (_nseEquity.TryGetValue(sym, out securityId))
            {
                return true;
            }

            if (IndexUniverse.TryGetEquityTradingSymbol(sym, out var nse) && !sym.Equals(nse, StringComparison.OrdinalIgnoreCase))
            {
                return _nseEquity.TryGetValue(nse, out securityId);
            }

            return false;
        }
    }

    public IReadOnlyDictionary<string, int> EquityMapSnapshot()
    {
        EnsureLoaded();
        lock (_gate)
        {
            return new Dictionary<string, int>(_nseEquity, StringComparer.OrdinalIgnoreCase);
        }
    }

    public bool TryResolveFnoTradingSymbol(IEnumerable<string> tradingSymbolCandidates, out DhanFnoInstrument instrument)
    {
        instrument = default;
        if (!_options.Enabled
            || (!_options.UseForDerivativesCharts && !_options.UseForDerivativesLtp))
        {
            return false;
        }

        EnsureLoaded();
        lock (_gate)
        {
            foreach (var candidate in tradingSymbolCandidates)
            {
                var key = candidate.Trim().ToUpperInvariant();
                if (key.Length == 0)
                {
                    continue;
                }

                if (_fnoByTradingSymbol.TryGetValue(key, out instrument))
                {
                    return true;
                }
            }
        }

        return false;
    }

    public bool TryGetFnoBySecurityId(int securityId, out DhanFnoInstrument instrument)
    {
        instrument = default;
        EnsureLoaded();
        lock (_gate)
        {
            foreach (var kv in _fnoByTradingSymbol)
            {
                if (kv.Value.SecurityId == securityId)
                {
                    instrument = kv.Value;
                    return true;
                }
            }
        }

        return false;
    }

    public bool TryGetEquitySymbolBySecurityId(int securityId, out string boardName)
    {
        boardName = "";
        if (securityId <= 0)
        {
            return false;
        }

        EnsureLoaded();
        lock (_gate)
        {
            foreach (var kv in _nseEquity)
            {
                if (kv.Value == securityId)
                {
                    boardName = kv.Key;
                    return true;
                }
            }
        }

        return false;
    }

    public bool TryResolveOrderInstrument(
        string exchange,
        string tradingSymbol,
        out int securityId,
        out string exchangeSegment,
        out string instrument)
    {
        securityId = 0;
        exchangeSegment = "";
        instrument = "EQUITY";
        if (!_options.Enabled)
        {
            return false;
        }

        var sym = tradingSymbol.Trim().ToUpperInvariant();
        if (sym.Length == 0)
        {
            return false;
        }

        EnsureLoaded();
        lock (_gate)
        {
            if (_fnoByTradingSymbol.TryGetValue(sym, out var fno))
            {
                securityId = fno.SecurityId;
                exchangeSegment = fno.ExchangeSegment;
                instrument = fno.Instrument;
                return true;
            }

            if (_nseEquity.TryGetValue(sym, out securityId))
            {
                exchangeSegment = DhanOrderMapping.MapExchangeSegment(exchange, isDerivative: false);
                instrument = "EQUITY";
                return true;
            }

            var board = sym.Split('-')[0];
            if (_nseEquity.TryGetValue(board, out securityId))
            {
                exchangeSegment = DhanOrderMapping.MapExchangeSegment(exchange, isDerivative: false);
                instrument = "EQUITY";
                return true;
            }
        }

        return false;
    }

    private void EnsureLoaded()
    {
        if (_loadedAt > DateTimeOffset.UtcNow - CacheTtl && _nseEquity.Count > 0)
        {
            return;
        }

        lock (_gate)
        {
            if (_loadedAt > DateTimeOffset.UtcNow - CacheTtl && _nseEquity.Count > 0)
            {
                return;
            }

            var cached = LoadFromDiskCache();
            if (cached is not null)
            {
                _nseEquity = cached;
                _loadedAt = DateTimeOffset.UtcNow;
            }
        }

        if (_nseEquity.Count > 0)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _downloadInFlight, 1, 0) == 0)
        {
            try
            {
                TryDownloadAndParse();
            }
            finally
            {
                Interlocked.Exchange(ref _downloadInFlight, 0);
            }
        }
    }

    private void TryDownloadAndParse()
    {
        try
        {
            var url = string.IsNullOrWhiteSpace(_options.ScripMasterUrl) ? DefaultUrl : _options.ScripMasterUrl.Trim();
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            using var res = _http.Send(req);
            if (!res.IsSuccessStatusCode)
            {
                _log.LogWarning("Dhan scrip master download failed: HTTP {Code}", (int)res.StatusCode);
                return;
            }

            var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            var parsed = ParseCompactCsvMaps(text);
            if (parsed.Equity.Count == 0 && parsed.Fno.Count == 0)
            {
                _log.LogWarning("Dhan scrip master parsed 0 NSE equity / FNO rows.");
                return;
            }

            var cachePath = CachePath();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
                File.WriteAllText(cachePath, text);
            }
            catch (Exception ex)
            {
                _log.LogDebug(ex, "Could not write scrip master cache");
            }

            lock (_gate)
            {
                _nseEquity = parsed.Equity;
                _fnoByTradingSymbol = parsed.Fno;
                _loadedAt = DateTimeOffset.UtcNow;
            }

            _log.LogInformation(
                "Loaded {Equity} NSE equity and {Fno} F&O security IDs from Dhan scrip master.",
                parsed.Equity.Count,
                parsed.Fno.Count);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Dhan scrip master download failed");
        }
    }

    private Dictionary<string, int>? LoadFromDiskCache()
    {
        var path = CachePath();
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var age = DateTimeOffset.UtcNow - File.GetLastWriteTimeUtc(path);
            if (age > CacheTtl)
            {
                return null;
            }

            var text = File.ReadAllText(path);
            var parsed = ParseCompactCsvMaps(text);
            if (parsed.Equity.Count == 0 && parsed.Fno.Count == 0)
            {
                return null;
            }

            _fnoByTradingSymbol = parsed.Fno;
            return parsed.Equity.Count > 0 ? parsed.Equity : new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            _log.LogDebug(ex, "Scrip master cache read failed");
            return null;
        }
    }

    private string CachePath() =>
        Path.Combine(_env.ContentRootPath, "data", "dhan-scrip-master-compact.csv");

    internal static Dictionary<string, int> ParseCompactCsv(string csv) =>
        ParseCompactCsvMaps(csv).Equity;

    internal static (Dictionary<string, int> Equity, Dictionary<string, DhanFnoInstrument> Fno) ParseCompactCsvMaps(string csv)
    {
        var equity = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var fno = new Dictionary<string, DhanFnoInstrument>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(csv);
        var header = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(header))
        {
            return (equity, fno);
        }

        var cols = SplitCsvLine(header);
        var exchIdx = FindColumn(cols, "SEM_EXM_EXCH_ID", "EXCH_ID");
        var symIdx = FindColumn(cols, "SEM_TRADING_SYMBOL", "SEM_SYMBOL_NAME", "SM_SYMBOL_NAME");
        var idIdx = FindColumn(cols, "SEM_SMST_SECURITY_ID", "SECURITY_ID");
        var instIdx = FindColumn(cols, "SEM_INSTRUMENT_NAME", "INSTRUMENT");
        if (symIdx < 0 || idIdx < 0)
        {
            return (equity, fno);
        }

        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            if (line.Length == 0)
            {
                continue;
            }

            var parts = SplitCsvLine(line);
            if (parts.Length <= Math.Max(symIdx, idIdx))
            {
                continue;
            }

            var exchange = exchIdx >= 0 ? parts[exchIdx].Trim().ToUpperInvariant() : "NSE";
            if (exchange is not ("NSE" or "BSE"))
            {
                continue;
            }

            var inst = instIdx >= 0 ? parts[instIdx].Trim().ToUpperInvariant() : "EQUITY";
            var symbol = parts[symIdx].Trim().ToUpperInvariant();
            if (symbol.Length == 0)
            {
                continue;
            }

            if (!int.TryParse(parts[idIdx].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                continue;
            }

            if (inst.Equals("EQUITY", StringComparison.OrdinalIgnoreCase) && exchange == "NSE")
            {
                equity[symbol] = id;
                continue;
            }

            if (!IsFnoInstrument(inst))
            {
                continue;
            }

            var segment = exchange == "BSE" ? "BSE_FNO" : "NSE_FNO";
            fno[symbol] = new DhanFnoInstrument(id, segment, inst, symbol);
        }

        return (equity, fno);
    }

    private static bool IsFnoInstrument(string inst) =>
        inst is "FUTIDX" or "OPTIDX" or "FUTSTK" or "OPTSTK" or "FUTCOM" or "OPTCOM";

    private static int FindColumn(string[] headers, params string[] names)
    {
        for (var i = 0; i < headers.Length; i++)
        {
            foreach (var name in names)
            {
                if (headers[i].Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    return i;
                }
            }
        }

        return -1;
    }

    private static string[] SplitCsvLine(string line)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuote = false;
        foreach (var ch in line)
        {
            if (ch == '"')
            {
                inQuote = !inQuote;
                continue;
            }

            if (ch == ',' && !inQuote)
            {
                parts.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(ch);
        }

        parts.Add(current.ToString());
        return parts.ToArray();
    }
}