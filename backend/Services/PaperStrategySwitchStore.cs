using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services;

public sealed record PaperStrategySwitch(
    string StrategyCode,
    string Label,
    string Universe,
    bool Enabled,
    DateTimeOffset? ChangedUtc,
    string? ChangedBy);

/// <summary>
/// Per-strategy ON/OFF for paper automation, persisted in SQLite. Unknown or never-set strategies default to ON.
/// OFF blocks new entries only; open paper positions keep their normal exits.
/// </summary>
public sealed class PaperStrategySwitchStore
{
    public static readonly IReadOnlyList<(string Code, string Label, string Universe)> Strategies =
    [
        (ZoneBoardPattern.B1BreakLong, "Zone B1 break → B2", "NIFTY, BANKNIFTY, FINNIFTY, SENSEX"),
        (ZoneBoardPattern.S1BreakShort, "Zone S1 break → S2", "NIFTY, BANKNIFTY, FINNIFTY, SENSEX"),
        (ZoneBoardPattern.S2BounceLong, "Zone S2 bounce → B1", "NIFTY, BANKNIFTY, FINNIFTY, SENSEX"),
        (ZoneRejectionPattern.B1RejectionToS2, "B1 rejection → S2", "NIFTY, BANKNIFTY, FINNIFTY, SENSEX"),
        (TenAmIntradayPattern.HighFadeStrategy, "10 AM high fade → day low", "Indices + Nifty 50 stocks"),
        (TenAmIntradayPattern.LowBreakStrategy, "10 AM low break → day open", "Indices + Nifty 50 stocks"),
        (GapDayStudy.ClueFailedRallyGapDown, "Gap down after failed rally", "Nifty 50 stocks"),
        (GapDayStudy.ClueDistributionGapDown, "Gap down after distribution", "Nifty 50 stocks"),
        (GapDayStudy.ClueWeakCloseGapDown, "Gap down after close below S1", "Nifty 50 stocks"),
        (GapDayStudy.ClueStrongCloseGapUp, "Gap up after close above B1", "Nifty 50 stocks"),
        ("NAKED_STOCK_OPTION_SHORT", "Naked stock option short", "Nifty 50 stocks"),
        ("NAKED_INDEX_FUTURE", "Naked index future", "Indices"),
        ("NAKED_STOCK_FUTURE", "Naked stock future", "Stocks"),
    ];

    private readonly object _gate = new();
    private readonly string _connectionString;
    private readonly ConcurrentDictionary<string, (bool Enabled, DateTimeOffset ChangedUtc, string ChangedBy)> _cache =
        new(StringComparer.OrdinalIgnoreCase);

    public PaperStrategySwitchStore(IConfiguration configuration, DatabaseOptions database)
    {
        var path = DatabaseConnectionResolver.ResolveSqliteDatabasePath(configuration, database);
        _connectionString = DatabaseConnectionResolver.BuildSqliteConnectionString(path);
        Initialize();
        Load();
    }

    public static bool IsKnown(string strategyCode) =>
        Strategies.Any(s => s.Code.Equals(strategyCode, StringComparison.OrdinalIgnoreCase));

    public bool IsEnabled(string strategyCode) =>
        !_cache.TryGetValue(strategyCode, out var state) || state.Enabled;

    public IReadOnlyList<PaperStrategySwitch> List() =>
        Strategies.Select(s =>
        {
            var found = _cache.TryGetValue(s.Code, out var state);
            return new PaperStrategySwitch(
                s.Code,
                s.Label,
                s.Universe,
                !found || state.Enabled,
                found ? state.ChangedUtc : null,
                found ? state.ChangedBy : null);
        }).ToList();

    public PaperStrategySwitch? Set(string strategyCode, bool enabled, string actor)
    {
        var known = Strategies.FirstOrDefault(s => s.Code.Equals(strategyCode, StringComparison.OrdinalIgnoreCase));
        if (known.Code is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        lock (_gate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO paper_strategy_switches(strategy_code,enabled,changed_utc,changed_by)
                VALUES($code,$enabled,$utc,$by)
                ON CONFLICT(strategy_code) DO UPDATE SET
                    enabled=excluded.enabled,
                    changed_utc=excluded.changed_utc,
                    changed_by=excluded.changed_by;
                """;
            command.Parameters.AddWithValue("$code", known.Code);
            command.Parameters.AddWithValue("$enabled", enabled ? 1 : 0);
            command.Parameters.AddWithValue("$utc", now.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$by", actor);
            command.ExecuteNonQuery();
            _cache[known.Code] = (enabled, now, actor);
        }

        return new PaperStrategySwitch(known.Code, known.Label, known.Universe, enabled, now, actor);
    }

    private void Initialize()
    {
        lock (_gate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE IF NOT EXISTS paper_strategy_switches (
                    strategy_code TEXT PRIMARY KEY,
                    enabled INTEGER NOT NULL,
                    changed_utc TEXT NOT NULL,
                    changed_by TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
        }
    }

    private void Load()
    {
        lock (_gate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT strategy_code,enabled,changed_utc,changed_by FROM paper_strategy_switches;";
            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                _cache[reader.GetString(0)] = (
                    reader.GetInt32(1) == 1,
                    DateTimeOffset.Parse(reader.GetString(2), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    reader.GetString(3));
            }
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
