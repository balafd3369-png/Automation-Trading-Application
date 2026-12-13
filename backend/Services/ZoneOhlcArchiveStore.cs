using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using TradeWithBeast.Configuration;
using static TradeWithBeast.Services.ZoneOhlcConsistency;

namespace TradeWithBeast.Services;

/// <summary>Persists verified zone OHLC inputs for 14 IST sessions so levels recover after bad broker ticks.</summary>
public sealed class ZoneOhlcArchiveStore
{
    private const int RetainSessions = 14;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly ILogger<ZoneOhlcArchiveStore> _log;
    private ArchiveFile _file = new();

    public ZoneOhlcArchiveStore(
        IConfiguration configuration,
        DatabaseOptions database,
        ILogger<ZoneOhlcArchiveStore> log)
    {
        var dbPath = DatabaseConnectionResolver.ResolveSqliteDatabasePath(configuration, database);
        var dir = Path.GetDirectoryName(dbPath) ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "TradeWithBeast");
        _path = Path.Combine(dir, "zone-ohlc-archive.json");
        _log = log;
        Load();
    }

    public void RecordVerified(string symbol, ZoneInputs inputs, IReadOnlyList<SessionDay> completed)
    {
        var key = symbol.Trim().ToUpperInvariant();
        lock (_gate)
        {
            if (!_file.Symbols.TryGetValue(key, out var row))
            {
                row = new SymbolArchive();
                _file.Symbols[key] = row;
            }

            row.LastVerified = inputs;
            foreach (var day in completed)
            {
                var idx = row.Sessions.FindIndex(s => s.TradeDate == day.TradeDate);
                var entry = new SessionEntry(day.TradeDate, day.High, day.Low, day.Close, day.Open, inputs.Source);
                if (idx < 0)
                {
                    row.Sessions.Add(entry);
                }
                else
                {
                    row.Sessions[idx] = entry;
                }
            }

            row.Sessions = row.Sessions
                .OrderBy(s => s.TradeDate)
                .TakeLast(RetainSessions)
                .ToList();
            Save();
        }
    }

    public bool TryGetVerifiedInputs(string symbol, DateOnly tradeDate, out ZoneInputs inputs)
    {
        var key = symbol.Trim().ToUpperInvariant();
        lock (_gate)
        {
            inputs = default!;
            if (!_file.Symbols.TryGetValue(key, out var row) || row.LastVerified is null)
            {
                return false;
            }

            if (row.LastVerified.VerifiedForTradeDate != tradeDate)
            {
                return false;
            }

            // If the most recent stored session is older than the expected yesterday,
            // the archive is missing at least one session — treat as stale.
            var latestSession = row.Sessions.OrderByDescending(s => s.TradeDate).FirstOrDefault();
            if (latestSession is not null)
            {
                var expectedYesterday = NseCashSession.LastTradedSessionDateBefore(tradeDate);
                if (latestSession.TradeDate < expectedYesterday)
                {
                    return false;
                }
            }

            inputs = row.LastVerified;
            return true;
        }
    }

    public bool TryRebuildInputs(string symbol, DateOnly tradeDate, decimal todayOpen, out ZoneInputs inputs)
    {
        var key = symbol.Trim().ToUpperInvariant();
        lock (_gate)
        {
            inputs = default!;
            if (!_file.Symbols.TryGetValue(key, out var row) || row.Sessions.Count < 2)
            {
                return false;
            }

            var completed = row.Sessions
                .OrderBy(s => s.TradeDate)
                .Where(s => s.TradeDate < tradeDate)
                .Select(s => new SessionDay(s.TradeDate, s.High, s.Low, s.Close, s.Open))
                .ToList();
            if (completed.Count < 2)
            {
                return false;
            }

            // Guard: if the most recent completed session is not "yesterday", the archive
            // is missing at least one session (e.g. a gap-down day). Force fresh load.
            var expectedYesterday = NseCashSession.LastTradedSessionDateBefore(tradeDate);
            if (completed[^1].TradeDate < expectedYesterday)
            {
                return false;
            }

            var open = todayOpen > 0 ? todayOpen : row.LastVerified?.TodayOpen ?? 0;
            if (open <= 0)
            {
                return false;
            }

            inputs = BuildFromSessions(completed, open, tradeDate, SourceArchive);
            return true;
        }
    }

    /// <summary>
    /// Removes archive entries whose most-recent session is too far in the past
    /// (more than 1 trading day before <paramref name="today"/>). Called at startup
    /// so stale data accumulated during long weekends or broker outages is cleared.
    /// </summary>
    public void PurgeStaleEntries(DateOnly today)
    {
        var expectedYesterday = NseCashSession.LastTradedSessionDateBefore(today);
        lock (_gate)
        {
            var toRemove = _file.Symbols
                .Where(kv =>
                {
                    var latestSession = kv.Value.Sessions.OrderByDescending(s => s.TradeDate).FirstOrDefault();
                    return latestSession is not null && latestSession.TradeDate < expectedYesterday;
                })
                .Select(kv => kv.Key)
                .ToList();

            if (toRemove.Count == 0)
            {
                return;
            }

            foreach (var key in toRemove)
            {
                _file.Symbols.Remove(key);
            }

            _log.LogInformation(
                "Zone archive: purged {Count} stale entries (latest session < {Expected}): {Symbols}",
                toRemove.Count,
                expectedYesterday,
                string.Join(", ", toRemove));
            Save();
        }
    }

    /// <summary>
    /// Returns verified daily OHLC sessions for <paramref name="symbol"/> with trade dates
    /// strictly before <paramref name="beforeDate"/>, ordered oldest-first.
    /// Uses the archive's persisted data — no API call needed.
    /// </summary>
    public List<(DateOnly TradeDate, decimal Open, decimal High, decimal Low, decimal Close)>
        GetSessionsForChart(string symbol, DateOnly beforeDate)
    {
        var key = symbol.Trim().ToUpperInvariant();
        lock (_gate)
        {
            if (!_file.Symbols.TryGetValue(key, out var row))
            {
                return [];
            }

            return row.Sessions
                .Where(s => s.TradeDate < beforeDate)
                .OrderBy(s => s.TradeDate)
                .Select(s => (s.TradeDate, s.Open, s.High, s.Low, s.Close))
                .ToList();
        }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return;
            }

            var json = File.ReadAllText(_path);
            _file = JsonSerializer.Deserialize<ArchiveFile>(json) ?? new ArchiveFile();
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Zone OHLC archive load failed; starting fresh.");
            _file = new ArchiveFile();
        }
    }

    private void Save()
    {
        try
        {
            var dir = Path.GetDirectoryName(_path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            File.WriteAllText(_path, JsonSerializer.Serialize(_file, JsonOpts));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Zone OHLC archive save failed.");
        }
    }

    private sealed class ArchiveFile
    {
        public Dictionary<string, SymbolArchive> Symbols { get; set; } =
            new(StringComparer.OrdinalIgnoreCase);
    }

    private sealed class SymbolArchive
    {
        public List<SessionEntry> Sessions { get; set; } = [];
        public ZoneInputs? LastVerified { get; set; }
    }

    private sealed record SessionEntry(
        DateOnly TradeDate,
        decimal High,
        decimal Low,
        decimal Close,
        decimal Open,
        string Source);
}