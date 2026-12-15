using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using TradeWithBeast.Broker;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services.MarketData;

/// <summary>
/// Persists resolved m.Stock NSE EQ instrument tokens so restarts can subscribe every live equity immediately
/// instead of re-resolving them one by one against the rate-limited quote API.
/// </summary>
public sealed class EquityInstrumentTokenStore
{
    private readonly object _gate = new();
    private readonly string _connectionString;

    public EquityInstrumentTokenStore(IConfiguration configuration, DatabaseOptions database)
    {
        var path = DatabaseConnectionResolver.ResolveSqliteDatabasePath(configuration, database);
        _connectionString = DatabaseConnectionResolver.BuildSqliteConnectionString(path);
        Initialize();
        LoadIntoUniverse();
    }

    public int LoadedCount { get; private set; }

    public void Save(string symbol, int token)
    {
        var name = symbol.Trim().ToUpperInvariant();
        if (token <= 0 || string.IsNullOrEmpty(name))
        {
            return;
        }

        lock (_gate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                INSERT INTO equity_instrument_tokens(symbol,token,resolved_utc)
                VALUES($symbol,$token,$utc)
                ON CONFLICT(symbol) DO UPDATE SET
                    token=excluded.token,
                    resolved_utc=excluded.resolved_utc;
                """;
            command.Parameters.AddWithValue("$symbol", name);
            command.Parameters.AddWithValue("$token", token);
            command.Parameters.AddWithValue("$utc", DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture));
            command.ExecuteNonQuery();
        }
    }

    private void Initialize()
    {
        lock (_gate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText =
                """
                CREATE TABLE IF NOT EXISTS equity_instrument_tokens (
                    symbol TEXT PRIMARY KEY,
                    token INTEGER NOT NULL,
                    resolved_utc TEXT NOT NULL
                );
                """;
            command.ExecuteNonQuery();
        }
    }

    private void LoadIntoUniverse()
    {
        lock (_gate)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT symbol,token FROM equity_instrument_tokens;";
            using var reader = command.ExecuteReader();
            var count = 0;
            while (reader.Read())
            {
                var symbol = reader.GetString(0);
                if (IndexUniverse.TryGetEquityInstrumentToken(symbol, out _))
                {
                    continue;
                }

                IndexUniverse.RegisterEquityInstrumentToken(symbol, reader.GetInt32(1));
                count++;
            }

            LoadedCount = count;
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        return connection;
    }
}
