using System.Globalization;
using System.Text.RegularExpressions;
using TradeWithBeast.Broker;

namespace TradeWithBeast.Services;

/// <summary>
/// Exchange-defined F&amp;O lot sizes (same for every broker), read from the public instrument master.
/// Lots change per expiry series, so lookups are expiry-aware.
/// </summary>
public sealed partial class ExchangeLotCatalog
{
    private const string DefaultUrl = "https://images.dhan.co/api-data/api-scrip-master.csv";
    private static readonly TimeSpan CacheTtl = TimeSpan.FromHours(20);

    private readonly HttpClient _http;
    private readonly DhanOptions _options;
    private readonly IWebHostEnvironment _env;
    private readonly ILogger<ExchangeLotCatalog> _log;
    private volatile LotTable _table = LotTable.Empty;

    public ExchangeLotCatalog(
        IHttpClientFactory httpFactory,
        DhanOptions options,
        IWebHostEnvironment env,
        ILogger<ExchangeLotCatalog> log)
    {
        _http = httpFactory.CreateClient("dhan-scrip");
        _options = options;
        _env = env;
        _log = log;
    }

    public int UnderlyingCount => _table.Count;

    public int? LotSize(string underlying, DateOnly? expiry) =>
        _table.Lookup(underlying, expiry, IstToday());

    public async Task RefreshAsync(CancellationToken ct)
    {
        var path = CachePath();
        string? text = null;
        if (File.Exists(path) && DateTime.UtcNow - File.GetLastWriteTimeUtc(path) < CacheTtl)
        {
            text = await File.ReadAllTextAsync(path, ct);
        }
        else
        {
            text = await DownloadAsync(path, ct);
            if (text is null && File.Exists(path))
            {
                text = await File.ReadAllTextAsync(path, ct);
            }
        }

        if (text is null)
        {
            return;
        }

        var table = Parse(text);
        if (table.Count == 0)
        {
            _log.LogWarning("Exchange lot catalog parsed 0 F&O underlyings; keeping configured lot sizes.");
            return;
        }

        _table = table;
        _log.LogInformation("Loaded exchange lot sizes for {Count} F&O underlyings.", table.Count);
    }

    private async Task<string?> DownloadAsync(string path, CancellationToken ct)
    {
        try
        {
            var url = string.IsNullOrWhiteSpace(_options.ScripMasterUrl) ? DefaultUrl : _options.ScripMasterUrl.Trim();
            var text = await _http.GetStringAsync(url, ct);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, text, ct);
            return text;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _log.LogWarning(ex, "Exchange lot catalog download failed");
            return null;
        }
    }

    private string CachePath() =>
        Path.Combine(_env.ContentRootPath, "data", "exchange-instrument-master.csv");

    private static DateOnly IstToday() =>
        DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

    [GeneratedRegex(@"^(?<u>.+?)-[A-Za-z]{3}\d{4}-", RegexOptions.CultureInvariant)]
    private static partial Regex UnderlyingPrefix();

    internal static LotTable Parse(string csv)
    {
        var rows = new Dictionary<string, Dictionary<DateOnly, (int Lot, bool Nse)>>(StringComparer.OrdinalIgnoreCase);
        using var reader = new StringReader(csv);
        var header = reader.ReadLine();
        if (string.IsNullOrWhiteSpace(header))
        {
            return LotTable.Empty;
        }

        var cols = header.Split(',');
        var exchIdx = Array.FindIndex(cols, c => c.Equals("SEM_EXM_EXCH_ID", StringComparison.OrdinalIgnoreCase));
        var instIdx = Array.FindIndex(cols, c => c.Equals("SEM_INSTRUMENT_NAME", StringComparison.OrdinalIgnoreCase));
        var symIdx = Array.FindIndex(cols, c => c.Equals("SEM_TRADING_SYMBOL", StringComparison.OrdinalIgnoreCase));
        var lotIdx = Array.FindIndex(cols, c => c.Equals("SEM_LOT_UNITS", StringComparison.OrdinalIgnoreCase));
        var expIdx = Array.FindIndex(cols, c => c.Equals("SEM_EXPIRY_DATE", StringComparison.OrdinalIgnoreCase));
        if (exchIdx < 0 || instIdx < 0 || symIdx < 0 || lotIdx < 0 || expIdx < 0)
        {
            return LotTable.Empty;
        }

        var maxIdx = new[] { exchIdx, instIdx, symIdx, lotIdx, expIdx }.Max();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var parts = line.Split(',');
            if (parts.Length <= maxIdx)
            {
                continue;
            }

            var inst = parts[instIdx].Trim().ToUpperInvariant();
            if (inst is not ("FUTIDX" or "OPTIDX" or "FUTSTK" or "OPTSTK"))
            {
                continue;
            }

            var exchange = parts[exchIdx].Trim().ToUpperInvariant();
            if (exchange is not ("NSE" or "BSE"))
            {
                continue;
            }

            var match = UnderlyingPrefix().Match(parts[symIdx].Trim());
            if (!match.Success
                || !decimal.TryParse(parts[lotIdx].Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var lotRaw)
                || lotRaw < 1
                || parts[expIdx].Trim().Length < 10
                || !DateOnly.TryParseExact(parts[expIdx].Trim()[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var expiry))
            {
                continue;
            }

            var underlying = match.Groups["u"].Value.ToUpperInvariant();
            if (!rows.TryGetValue(underlying, out var byExpiry))
            {
                byExpiry = new Dictionary<DateOnly, (int, bool)>();
                rows[underlying] = byExpiry;
            }

            var isNse = exchange == "NSE";
            if (byExpiry.TryGetValue(expiry, out var existing) && existing.Nse && !isNse)
            {
                continue;
            }

            byExpiry[expiry] = ((int)lotRaw, isNse);
        }

        return new LotTable(rows.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.OrderBy(e => e.Key).Select(e => (e.Key, e.Value.Lot)).ToArray(),
            StringComparer.OrdinalIgnoreCase));
    }

    internal sealed class LotTable(IReadOnlyDictionary<string, (DateOnly Expiry, int Lot)[]> rows)
    {
        public static readonly LotTable Empty = new(new Dictionary<string, (DateOnly, int)[]>());

        public int Count => rows.Count;

        public int? Lookup(string underlying, DateOnly? expiry, DateOnly today)
        {
            if (string.IsNullOrWhiteSpace(underlying))
            {
                return null;
            }

            var key = underlying.Trim();
            if (!rows.TryGetValue(key, out var series)
                && !(IndexUniverse.TryGetEquityTradingSymbol(key, out var nse) && rows.TryGetValue(nse, out series)))
            {
                return null;
            }

            var from = expiry ?? today;
            foreach (var (seriesExpiry, lot) in series)
            {
                if (seriesExpiry >= from)
                {
                    return lot;
                }
            }

            return series.Length > 0 ? series[^1].Lot : null;
        }
    }
}

public sealed class ExchangeLotCatalogHostedService(
    ExchangeLotCatalog catalog,
    ILogger<ExchangeLotCatalogHostedService> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        InstrumentLotMetadata.UseExchangeLots(catalog.LotSize);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await catalog.RefreshAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log.LogWarning(ex, "Exchange lot catalog refresh failed; configured lot sizes stay in use.");
            }

            await Task.Delay(catalog.UnderlyingCount > 0 ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(5), stoppingToken);
        }
    }
}
