using System.Diagnostics;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Npgsql;
using NpgsqlTypes;
using TradeWithBeast.Configuration;

namespace TradeWithBeast.Services.MarketData;

public sealed class TimescaleCandleStore : ICandleStore
{
    private readonly ChartOptions _options;
    private readonly ILogger<TimescaleCandleStore> _log;

    public TimescaleCandleStore(IOptions<ChartOptions> options, ILogger<TimescaleCandleStore> log)
    {
        _options = options.Value;
        _log = log;
    }

    private string? ConnectionString => _options.TimescaleConnection;

    public async Task EnsureSchemaAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return;
        }

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);
        const string sql = """
            CREATE EXTENSION IF NOT EXISTS timescaledb;
            CREATE TABLE IF NOT EXISTS candles (
                symbol   text NOT NULL,
                interval text NOT NULL,
                bar_time timestamptz NOT NULL,
                open     numeric NOT NULL,
                high     numeric NOT NULL,
                low      numeric NOT NULL,
                close    numeric NOT NULL,
                volume   bigint NOT NULL DEFAULT 0,
                source   text NOT NULL DEFAULT 'seed',
                PRIMARY KEY (symbol, interval, bar_time)
            );
            """;
        await using (var cmd = new NpgsqlCommand(sql, conn))
        {
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        try
        {
            await using var hypertable = new NpgsqlCommand(
                "SELECT create_hypertable('candles', 'bar_time', if_not_exists => TRUE);",
                conn);
            await hypertable.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException ex)
        {
            _log.LogDebug(ex, "Timescale hypertable step skipped ({SqlState})", ex.SqlState);
        }
    }

    public async Task UpsertCandlesAsync(IReadOnlyList<PlatformCandleRow> rows, CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0 || string.IsNullOrWhiteSpace(ConnectionString))
        {
            _log.LogDebug("Timescale upsert skipped — {RowCount} rows, connection configured={HasConnection}",
                rows.Count,
                !string.IsNullOrWhiteSpace(ConnectionString));
            return;
        }

        var first = rows[0];
        var sw = Stopwatch.StartNew();
        await using var conn = new NpgsqlConnection(ConnectionString);
        try
        {
            _log.LogDebug(
                "Timescale upsert OpenAsync starting {Symbol} {Interval} rows={Count} source={Source}",
                first.Symbol,
                first.Interval,
                rows.Count,
                first.Source);
            await conn.OpenAsync(cancellationToken);
            _log.LogDebug(
                "Timescale upsert OpenAsync completed in {Ms}ms {Symbol} {Interval}",
                sw.ElapsedMilliseconds,
                first.Symbol,
                first.Interval);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogError(
                ex,
                "Timescale upsert OpenAsync failed after {Ms}ms {Symbol} {Interval}",
                sw.ElapsedMilliseconds,
                first.Symbol,
                first.Interval);
            throw;
        }

        const string sql = """
            INSERT INTO candles (symbol, interval, bar_time, open, high, low, close, volume, source)
            VALUES (@symbol, @interval, @bar_time, @open, @high, @low, @close, @volume, @source)
            ON CONFLICT (symbol, interval, bar_time) DO UPDATE SET
                open = EXCLUDED.open,
                high = EXCLUDED.high,
                low = EXCLUDED.low,
                close = EXCLUDED.close,
                volume = EXCLUDED.volume,
                source = EXCLUDED.source;
            """;
        foreach (var row in rows)
        {
            var barTimeUtc = PlatformCandleTimestamp.ToPostgresTimestamptz(row.BarTime);
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 30 };
            cmd.Parameters.Add(new NpgsqlParameter("symbol", NpgsqlDbType.Text) { Value = row.Symbol.ToUpperInvariant() });
            cmd.Parameters.Add(new NpgsqlParameter("interval", NpgsqlDbType.Text) { Value = row.Interval });
            cmd.Parameters.Add(new NpgsqlParameter("bar_time", NpgsqlDbType.TimestampTz) { Value = barTimeUtc });
            cmd.Parameters.Add(new NpgsqlParameter("open", NpgsqlDbType.Numeric) { Value = row.Open });
            cmd.Parameters.Add(new NpgsqlParameter("high", NpgsqlDbType.Numeric) { Value = row.High });
            cmd.Parameters.Add(new NpgsqlParameter("low", NpgsqlDbType.Numeric) { Value = row.Low });
            cmd.Parameters.Add(new NpgsqlParameter("close", NpgsqlDbType.Numeric) { Value = row.Close });
            cmd.Parameters.Add(new NpgsqlParameter("volume", NpgsqlDbType.Bigint) { Value = row.Volume });
            cmd.Parameters.Add(new NpgsqlParameter("source", NpgsqlDbType.Text) { Value = row.Source });
            LogUpsertParameters(cmd, row.Symbol, row.Interval);
            try
            {
                await cmd.ExecuteNonQueryAsync(cancellationToken);
            }
            catch (Exception ex)
            {
                _log.LogError(
                    ex,
                    "Timescale upsert ExecuteNonQuery failed {Symbol} {Interval} barLocal={BarTimeLocal} barUtc={BarTimeUtc}",
                    row.Symbol,
                    row.Interval,
                    row.BarTime,
                    barTimeUtc);
                throw;
            }
        }
    }

    public async Task UpsertHistoricalCandlesAsync(IReadOnlyList<PlatformCandleRow> rows, CancellationToken cancellationToken = default)
    {
        if (rows.Count == 0 || string.IsNullOrWhiteSpace(ConnectionString))
        {
            return;
        }

        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);

        const string sql = """
            INSERT INTO candles (symbol, interval, bar_time, open, high, low, close, volume, source)
            VALUES (@symbol, @interval, @bar_time, @open, @high, @low, @close, @volume, @source)
            ON CONFLICT (symbol, interval, bar_time) DO UPDATE SET
                open = CASE WHEN candles.source = 'mstock-worker' AND NOT @closed THEN candles.open ELSE EXCLUDED.open END,
                high = CASE WHEN candles.source = 'mstock-worker' AND NOT @closed THEN candles.high ELSE EXCLUDED.high END,
                low = CASE WHEN candles.source = 'mstock-worker' AND NOT @closed THEN candles.low ELSE EXCLUDED.low END,
                close = CASE WHEN candles.source = 'mstock-worker' AND NOT @closed THEN candles.close ELSE EXCLUDED.close END,
                volume = CASE WHEN candles.source = 'mstock-worker' AND NOT @closed THEN candles.volume ELSE EXCLUDED.volume END,
                source = CASE WHEN candles.source = 'mstock-worker' AND NOT @closed THEN candles.source ELSE EXCLUDED.source END;
            """;

        var nowUtc = DateTimeOffset.UtcNow;
        foreach (var row in rows)
        {
            var barTimeUtc = PlatformCandleTimestamp.ToPostgresTimestamptz(row.BarTime);
            // A worker bar built across a stream gap is partial; broker history is authoritative once the bucket has closed.
            var closed = IsBucketClosed(row.BarTime, row.Interval, nowUtc);
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 60 };
            cmd.Parameters.Add(new NpgsqlParameter("closed", NpgsqlDbType.Boolean) { Value = closed });
            cmd.Parameters.Add(new NpgsqlParameter("symbol", NpgsqlDbType.Text) { Value = row.Symbol.ToUpperInvariant() });
            cmd.Parameters.Add(new NpgsqlParameter("interval", NpgsqlDbType.Text) { Value = row.Interval });
            cmd.Parameters.Add(new NpgsqlParameter("bar_time", NpgsqlDbType.TimestampTz) { Value = barTimeUtc });
            cmd.Parameters.Add(new NpgsqlParameter("open", NpgsqlDbType.Numeric) { Value = row.Open });
            cmd.Parameters.Add(new NpgsqlParameter("high", NpgsqlDbType.Numeric) { Value = row.High });
            cmd.Parameters.Add(new NpgsqlParameter("low", NpgsqlDbType.Numeric) { Value = row.Low });
            cmd.Parameters.Add(new NpgsqlParameter("close", NpgsqlDbType.Numeric) { Value = row.Close });
            cmd.Parameters.Add(new NpgsqlParameter("volume", NpgsqlDbType.Bigint) { Value = row.Volume });
            cmd.Parameters.Add(new NpgsqlParameter("source", NpgsqlDbType.Text) { Value = row.Source });
            await cmd.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    internal static bool IsBucketClosed(DateTimeOffset barTime, string interval, DateTimeOffset nowUtc)
    {
        var length = interval switch
        {
            "minute" => TimeSpan.FromMinutes(1),
            "5minute" => TimeSpan.FromMinutes(5),
            "15minute" => TimeSpan.FromMinutes(15),
            "30minute" => TimeSpan.FromMinutes(30),
            "60minute" or "hour" => TimeSpan.FromHours(1),
            _ => TimeSpan.FromDays(1),
        };
        return barTime + length <= nowUtc;
    }

    public async Task<int> DeleteCandlesBySourcesAsync(
        string symbol,
        string interval,
        IReadOnlyList<string> sources,
        CancellationToken cancellationToken = default)
    {
        if (sources.Count == 0 || string.IsNullOrWhiteSpace(ConnectionString))
        {
            return 0;
        }

        var sym = symbol.ToUpperInvariant();
        await using var conn = new NpgsqlConnection(ConnectionString);
        await conn.OpenAsync(cancellationToken);
        const string sql = """
            DELETE FROM candles
            WHERE symbol = @symbol AND interval = @interval AND source = ANY (@sources);
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("symbol", sym);
        cmd.Parameters.AddWithValue("interval", interval);
        cmd.Parameters.AddWithValue("sources", sources.ToArray());
        var deleted = await cmd.ExecuteNonQueryAsync(cancellationToken);
        _log.LogInformation(
            "Timescale deleted {Count} rows for {Symbol} {Interval} sources={Sources}",
            deleted,
            sym,
            interval,
            string.Join(',', sources));
        return deleted;
    }

    public async Task<IReadOnlyList<PlatformCandleRow>> ReadCandlesAsync(
        string symbol,
        string interval,
        int maxBars,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString) || maxBars <= 0)
        {
            return [];
        }

        var sym = symbol.ToUpperInvariant();
        try
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken);
            return await ReadCandlesCoreAsync(conn, sym, interval, maxBars, cancellationToken);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Timescale read failed for {Symbol} {Interval}", sym, interval);
            return [];
        }
    }

    private static async Task<IReadOnlyList<PlatformCandleRow>> ReadCandlesCoreAsync(
        NpgsqlConnection conn,
        string sym,
        string interval,
        int maxBars,
        CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT symbol, interval, bar_time, open, high, low, close, volume, source
            FROM candles
            WHERE symbol = @symbol AND interval = @interval
            ORDER BY bar_time DESC
            LIMIT @limit;
            """;
        await using var cmd = new NpgsqlCommand(sql, conn);
        cmd.Parameters.AddWithValue("symbol", sym);
        cmd.Parameters.AddWithValue("interval", interval);
        cmd.Parameters.AddWithValue("limit", maxBars);
        var list = new List<PlatformCandleRow>();
        await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            list.Add(new PlatformCandleRow(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetFieldValue<DateTimeOffset>(2),
                reader.GetDecimal(3),
                reader.GetDecimal(4),
                reader.GetDecimal(5),
                reader.GetDecimal(6),
                reader.GetInt64(7),
                reader.GetString(8)));
        }

        list.Reverse();
        return list;
    }

    public async Task<int> CountBarsForIstDateAsync(
        string symbol,
        string interval,
        DateOnly istDate,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return 0;
        }

        var sym = symbol.ToUpperInvariant();
        try
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken);
            const string sql = """
                SELECT COUNT(*)::int
                FROM candles
                WHERE symbol = @symbol
                  AND interval = @interval
                  AND (bar_time AT TIME ZONE 'Asia/Kolkata')::date = @ist_date;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("symbol", sym);
            cmd.Parameters.AddWithValue("interval", interval);
            cmd.Parameters.AddWithValue("ist_date", istDate.ToDateTime(TimeOnly.MinValue));
            var scalar = await cmd.ExecuteScalarAsync(cancellationToken);
            return scalar is int n ? n : Convert.ToInt32(scalar);
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Timescale count failed for {Symbol} {Interval} {Date}", sym, interval, istDate);
            return 0;
        }
    }

    public async Task<(int TotalBars, int DistinctSessionDays)> CountStoredDepthAsync(
        string symbol,
        string interval,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return (0, 0);
        }

        var sym = symbol.ToUpperInvariant();
        try
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken);
            const string sql = """
                SELECT COUNT(*)::int,
                       COUNT(DISTINCT (bar_time AT TIME ZONE 'Asia/Kolkata')::date)::int
                FROM candles
                WHERE symbol = @symbol AND interval = @interval;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("symbol", sym);
            cmd.Parameters.AddWithValue("interval", interval);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            if (!await reader.ReadAsync(cancellationToken))
            {
                return (0, 0);
            }

            return (reader.GetInt32(0), reader.GetInt32(1));
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Timescale depth count failed for {Symbol} {Interval}", sym, interval);
            return (0, 0);
        }
    }

    public async Task<IReadOnlyDictionary<DateOnly, int>> GetSessionBarCountsAsync(
        string symbol,
        string interval,
        DateOnly fromDateIst,
        DateOnly toDateIst,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return new Dictionary<DateOnly, int>();
        }

        var sym = symbol.ToUpperInvariant();
        try
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken);
            const string sql = """
                SELECT (bar_time AT TIME ZONE 'Asia/Kolkata')::date AS session_date,
                       COUNT(*)::int AS bar_count
                FROM candles
                WHERE symbol   = @symbol
                  AND interval = @interval
                  AND (bar_time AT TIME ZONE 'Asia/Kolkata')::date >= @from_date
                  AND (bar_time AT TIME ZONE 'Asia/Kolkata')::date <= @to_date
                GROUP BY session_date
                ORDER BY session_date;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("symbol",    sym);
            cmd.Parameters.AddWithValue("interval",  interval);
            cmd.Parameters.AddWithValue("from_date", fromDateIst.ToDateTime(TimeOnly.MinValue));
            cmd.Parameters.AddWithValue("to_date",   toDateIst.ToDateTime(TimeOnly.MinValue));
            var result = new Dictionary<DateOnly, int>();
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var date  = DateOnly.FromDateTime(reader.GetDateTime(0));
                var count = reader.GetInt32(1);
                result[date] = count;
            }

            return result;
        }
        catch (Exception ex)
        {
            _log.LogWarning(ex, "Timescale session bar count query failed for {Symbol} {Interval}", sym, interval);
            return new Dictionary<DateOnly, int>();
        }
    }

    public async Task<IReadOnlyDictionary<string, StoredSessionSnapshot>> ReadSessionSnapshotsAsync(
        DateOnly istDate,
        CancellationToken cancellationToken = default)
    {
        var result = new Dictionary<string, StoredSessionSnapshot>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return result;
        }

        var sessionStartUtc = new DateTimeOffset(istDate.ToDateTime(new TimeOnly(9, 15)), TimeSpan.FromHours(5.5)).ToUniversalTime();
        var sessionEndUtc = new DateTimeOffset(istDate.ToDateTime(new TimeOnly(15, 30)), TimeSpan.FromHours(5.5)).ToUniversalTime();
        try
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken);
            const string sql = """
                WITH today AS (
                    SELECT symbol,
                           (array_agg(open ORDER BY bar_time))[1] AS open,
                           (array_agg(close ORDER BY bar_time DESC))[1] AS close,
                           max(bar_time) AS last_bar
                    FROM candles
                    WHERE interval = 'minute' AND bar_time >= @from AND bar_time < @to
                    GROUP BY symbol
                ), prev AS (
                    SELECT DISTINCT ON (symbol) symbol, close
                    FROM candles
                    WHERE interval IN ('minute', '5minute', '15minute')
                      AND bar_time < @from
                      AND bar_time >= @from - interval '10 days'
                    ORDER BY symbol, bar_time DESC
                )
                SELECT t.symbol, t.open, t.close, t.last_bar, COALESCE(p.close, 0)
                FROM today t LEFT JOIN prev p ON p.symbol = t.symbol;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn) { CommandTimeout = 30 };
            cmd.Parameters.Add(new NpgsqlParameter("from", NpgsqlDbType.TimestampTz) { Value = sessionStartUtc });
            cmd.Parameters.Add(new NpgsqlParameter("to", NpgsqlDbType.TimestampTz) { Value = sessionEndUtc });
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                result[reader.GetString(0)] = new StoredSessionSnapshot(
                    reader.GetDecimal(1),
                    reader.GetDecimal(2),
                    reader.GetFieldValue<DateTimeOffset>(3),
                    reader.GetDecimal(4));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Timescale session snapshot query failed for {Date}", istDate);
        }

        return result;
    }

    public async Task<IReadOnlyList<StoredSessionOhlc>> ReadSessionOhlcAsync(
        string symbol,
        DateOnly throughDate,
        int maxSessions,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConnectionString) || string.IsNullOrWhiteSpace(symbol))
        {
            return [];
        }

        var sym = symbol.Trim().ToUpperInvariant();
        var take = Math.Clamp(maxSessions, 1, 30);
        try
        {
            await using var conn = new NpgsqlConnection(ConnectionString);
            await conn.OpenAsync(cancellationToken);
            const string sql = """
                WITH complete_sessions AS (
                    SELECT
                        (bar_time AT TIME ZONE 'Asia/Kolkata')::date AS session_date,
                        (array_agg(open ORDER BY bar_time))[1] AS session_open,
                        max(high) AS session_high,
                        min(low) AS session_low,
                        (array_agg(close ORDER BY bar_time DESC))[1] AS session_close
                    FROM candles
                    WHERE symbol = @symbol
                      AND interval = 'minute'
                      AND (bar_time AT TIME ZONE 'Asia/Kolkata')::date <= @through_date
                      AND (bar_time AT TIME ZONE 'Asia/Kolkata')::time >= time '09:15'
                      AND (bar_time AT TIME ZONE 'Asia/Kolkata')::time < time '15:30'
                    GROUP BY session_date
                    HAVING count(DISTINCT date_trunc('minute', bar_time)) >= 375
                ),
                selected AS (
                    SELECT session_date, session_open, session_high, session_low, session_close
                    FROM complete_sessions
                    ORDER BY session_date DESC
                    LIMIT @take
                )
                SELECT session_date, session_open, session_high, session_low, session_close
                FROM selected
                ORDER BY session_date;
                """;
            await using var cmd = new NpgsqlCommand(sql, conn);
            cmd.Parameters.AddWithValue("symbol", sym);
            cmd.Parameters.AddWithValue("through_date", throughDate.ToDateTime(TimeOnly.MinValue));
            cmd.Parameters.AddWithValue("take", take);

            var result = new List<StoredSessionOhlc>(take);
            await using var reader = await cmd.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                result.Add(new StoredSessionOhlc(
                    DateOnly.FromDateTime(reader.GetDateTime(0)),
                    reader.GetDecimal(1),
                    reader.GetDecimal(2),
                    reader.GetDecimal(3),
                    reader.GetDecimal(4)));
            }

            return result;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _log.LogWarning(ex, "Timescale historical session query failed for {Symbol} through {Date}", sym, throughDate);
            return [];
        }
    }

    private void LogUpsertParameters(NpgsqlCommand cmd, string symbol, string interval)
    {
        foreach (NpgsqlParameter param in cmd.Parameters)
        {
            var value = param.Value;
            var clr = value?.GetType().FullName ?? "null";
            _log.LogDebug(
                "Timescale upsert parameter {Name} npgsql={NpgsqlType} clr={ClrType} value={Value}",
                param.ParameterName,
                param.NpgsqlDbType,
                clr,
                value);
        }

        var barParam = cmd.Parameters["bar_time"];
        if (barParam?.Value is DateTimeOffset dto && dto.Offset != TimeSpan.Zero)
        {
            _log.LogError(
                "Timescale upsert bar_time is DateTimeOffset with offset {Offset} for {Symbol} {Interval}",
                dto.Offset,
                symbol,
                interval);
        }
    }
}