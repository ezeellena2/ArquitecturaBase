using System.Text.Json.Serialization;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

[JsonConverter(typeof(JsonStringEnumConverter<StatementKind>))]
internal enum StatementKind
{
    Agenda, Dequeue, Dispatch,
    Transaction, Session, Coordination, Maintenance, JobCreated, Other,
}

internal sealed record StatementCount(
    string Role, StatementKind Kind, long Calls, long Rows, double ExecutionMs,
    long SharedHits, long SharedReads, long SharedDirtied, long SharedWrites,
    double ReadMs, double WriteMs, long WalBytes)
{
    public bool IsDiscovery => Kind is StatementKind.Agenda or StatementKind.Dequeue or StatementKind.Dispatch;
}

/// <summary>
/// PostgreSQL 18.3. Sólo la base del ensayo y sentencias de primer nivel para no sumar dos veces el trabajo anidado.
/// El texto nunca sale del clasificador. Las consultas del observador usan otro rol y no integran la muestra.
/// </summary>
internal sealed class StatementDeltas
{
    private readonly Dictionary<(string Role, long QueryId, DateTime Since), StatementCount> _counts = [];
    private (long Evictions, DateTime Reset, string Version) _generation;

    internal static async Task<StatementDeltas> ReadAsync(NpgsqlConnection observer, CancellationToken ct)
    {
        const string sql = """
            SELECT dealloc, stats_reset, extversion FROM pg_stat_statements_info, pg_extension
            WHERE extname = 'pg_stat_statements';
            SELECT userid::regrole::text, queryid, stats_since, query, calls, rows, total_exec_time,
                   shared_blks_hit, shared_blks_read, shared_blks_dirtied, shared_blks_written,
                   shared_blk_read_time, shared_blk_write_time, wal_bytes::bigint
            FROM pg_stat_statements
            WHERE toplevel AND dbid = (SELECT oid FROM pg_database WHERE datname = current_database())
              AND userid IN ('api1'::regrole, 'api2'::regrole)
            """;
        await using var command = new NpgsqlCommand(sql, observer);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) throw new InvalidOperationException("Missing pg_stat_statements.");
        var snapshot = new StatementDeltas { _generation = (reader.GetInt64(0), reader.GetDateTime(1), reader.GetString(2)) };
        await reader.NextResultAsync(ct);
        while (await reader.ReadAsync(ct))
        {
            var role = reader.GetString(0);
            snapshot._counts.Add((role, reader.GetInt64(1), reader.GetDateTime(2)),
                new StatementCount(role, Classify(reader.GetString(3)), reader.GetInt64(4), reader.GetInt64(5), reader.GetDouble(6),
                    reader.GetInt64(7), reader.GetInt64(8), reader.GetInt64(9), reader.GetInt64(10), reader.GetDouble(11),
                    reader.GetDouble(12), reader.GetInt64(13)));
        }
        return snapshot;
    }

    internal StatementCount[] Since(StatementDeltas before)
    {
        if (_generation != before._generation || before._counts.Keys.Except(_counts.Keys).Any())
            throw new InvalidOperationException("Statement statistics were reset, replaced or evicted.");

        var changes = new List<StatementCount>();
        foreach (var (key, end) in _counts)
        {
            var start = before._counts.GetValueOrDefault(key);
            if (start is null)
            {
                changes.Add(end);
                continue;
            }
            if (end.Calls < start.Calls) throw new InvalidOperationException("Statement counter moved backwards.");
            if (end.Calls == start.Calls) continue;
            changes.Add(new(end.Role, end.Kind, end.Calls - start.Calls, end.Rows - start.Rows,
                end.ExecutionMs - start.ExecutionMs, end.SharedHits - start.SharedHits, end.SharedReads - start.SharedReads,
                end.SharedDirtied - start.SharedDirtied, end.SharedWrites - start.SharedWrites,
                end.ReadMs - start.ReadMs, end.WriteMs - start.WriteMs, end.WalBytes - start.WalBytes));
        }
        return [.. changes.GroupBy(row => (row.Role, row.Kind)).OrderBy(g => g.Key).Select(g =>
            new StatementCount(g.Key.Role, g.Key.Kind, g.Sum(x => x.Calls), g.Sum(x => x.Rows), g.Sum(x => x.ExecutionMs),
                g.Sum(x => x.SharedHits), g.Sum(x => x.SharedReads), g.Sum(x => x.SharedDirtied), g.Sum(x => x.SharedWrites),
                g.Sum(x => x.ReadMs), g.Sum(x => x.WriteMs), g.Sum(x => x.WalBytes)))];
    }

    // Firmas de la salida transaccional y Hangfire.PostgreSql 1.21.1. La agenda delayed y recurring comparte SQL normalizado.
    internal static StatementKind Classify(string sql)
    {
        var text = sql.Trim().Replace("\"", "", StringComparison.Ordinal).ToLowerInvariant();
        bool Has(string token) => text.Contains(token, StringComparison.Ordinal);
        bool Starts(string verb) => text.StartsWith(verb, StringComparison.Ordinal);
        if (Starts("begin") || Starts("commit") || Starts("rollback")) return StatementKind.Transaction;
        if (Starts("discard all")) return StatementKind.Session;
        if (Has("dispatch.events") && (Has("published_at is null") || Has("completed_at is null")) && Starts("select"))
            return StatementKind.Dispatch;
        if (Starts("select") && Has("hangfire.set") && Has("score")) return StatementKind.Agenda;
        if (Has("hangfire.jobqueue") && Has("skip locked")) return StatementKind.Dequeue;
        if (Starts("insert into hangfire.job ") || Starts("insert into hangfire.job(")) return StatementKind.JobCreated;
        if (Has("hangfire.lock") || Has("pg_try_advisory_xact_lock"))
            return StatementKind.Coordination;
        if (Has("hangfire.server") || (Starts("delete") && (Has("keep_until") || Has("expires") || Has("expireat"))))
            return StatementKind.Maintenance;
        return StatementKind.Other;
    }
}
