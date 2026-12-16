using System.Text.Json;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Infrastructure.Jobs;
using Npgsql;
using NpgsqlTypes;

namespace ArquitecturaBase.Infrastructure.Messaging;

internal sealed record Publication(Guid Id, string Queue, DateTime DueUtc);
internal sealed record Reservation(string? Body, int Attempt, DateTime? AvailableUtc);

internal sealed class DispatchStore(string database, Guid origin, IEnumerable<DispatchRoute> routes, TimeProvider time,
    IEnumerable<ScheduleInput> inputs)
{
    internal HashSet<Type> ScheduleInputs { get; } = inputs.Select(i => i.Entity).ToHashSet();
    private readonly Dictionary<Type, DispatchRoute> _routes = routes.ToDictionary(route => route.MessageType);
    internal Guid Origin => origin;
    internal IEnumerable<DispatchRoute> Routes => _routes.Values;

    internal NpgsqlConnection Listener() => new(new NpgsqlConnectionStringBuilder(database)
    {
        Pooling = false,
        TcpKeepAlive = true,
    }.ConnectionString);

    internal async Task EnqueueAsync(object message, DateTimeOffset? due, NpgsqlTransaction? transaction, CancellationToken ct)
    {
        var route = _routes[message.GetType()];
        var queue = route.Queue(route.Partition(message));
        await using var own = transaction is null ? new NpgsqlConnection(database) : null;
        if (own is not null) await own.OpenAsync(ct);
        await using var command = new NpgsqlCommand(
            "SELECT dispatch.enqueue($1, $2, $3, $4, 0)", own ?? transaction!.Connection, transaction);
        command.Parameters.AddWithValue(origin);
        command.Parameters.AddWithValue(queue);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(message, message.GetType()));
        command.Parameters.AddWithValue((due ?? time.GetUtcNow()).UtcDateTime);
        await command.ExecuteNonQueryAsync(ct);
    }

    // RegisterAll y TryRun toman el mismo lock distribuido de Hangfire antes de reservar una alarma.
    internal async Task WakeScheduleAsync(ScheduledJobsChanged signal, DateTime dueUtc, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT dispatch.enqueue($1, $2, $3, $4, 0, true)
            WHERE NOT EXISTS (SELECT FROM dispatch.events
                WHERE origin = $1 AND queue = $2 AND due_at = $4 AND completed_at IS NULL)
            """, connection);
        command.Parameters.AddWithValue(origin);
        command.Parameters.AddWithValue(_routes[typeof(ScheduledJobsChanged)].Name);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, JsonSerializer.Serialize(signal));
        command.Parameters.AddWithValue(dueUtc);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal async Task<List<Publication>> PendingAsync(NpgsqlConnection connection, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("""
            SELECT id, queue, due_at FROM dispatch.events
            WHERE origin = $1 AND published_at IS NULL ORDER BY sequence LIMIT 64
            """, connection);
        command.Parameters.AddWithValue(origin);
        var page = new List<Publication>();
        await using var reader = await command.ExecuteReaderAsync(ct);
        while (await reader.ReadAsync(ct))
            page.Add(new Publication(reader.GetGuid(0), reader.GetString(1), reader.GetDateTime(2)));
        return page;
    }

    internal static async Task ConfirmAsync(NpgsqlConnection connection, Guid id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT dispatch.confirm($1)", connection);
        command.Parameters.AddWithValue(id);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal async Task<bool> HasFailuresAsync(CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT EXISTS (SELECT FROM dispatch.events WHERE failure IS NOT NULL)
                OR EXISTS (SELECT FROM dispatch.quarantine)
            """, connection);
        return await command.ExecuteScalarAsync(ct) is true;
    }

    internal async Task RejectAsync(string queue, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT dispatch.reject(gen_random_uuid(), $1)", connection);
        command.Parameters.AddWithValue(queue);
        await command.ExecuteNonQueryAsync(ct);
    }

    internal async Task<Reservation?> ReserveAsync(string queue, Guid id, Guid token, long sessionKey, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand("SELECT * FROM dispatch.reserve($1, $2, $3, $4, $5)", connection);
        command.Parameters.AddWithValue(origin);
        command.Parameters.AddWithValue(queue);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(token);
        command.Parameters.AddWithValue(sessionKey);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        return new Reservation(reader.IsDBNull(0) ? null : reader.GetString(0), reader.GetInt32(1),
            reader.IsDBNull(2) ? null : reader.GetDateTime(2));
    }

    internal async Task FinishAsync(Guid id, Guid token, NextDispatch? next, int attempt, string? failure, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        // Sólo para avisos intercambiables con consumidor secuencial. El siguiente ya listo hará la vuelta.
        // Una reactivación sin más avisos conserva su continuación. Los reintentos y plazos nunca se fusionan.
        await using var command = new NpgsqlCommand("""
            SELECT dispatch.finish($1, $2, $3,
                CASE WHEN $7 IS NOT NULL AND EXISTS (
                    SELECT FROM dispatch.events WHERE queue = $7 AND payload = $4 AND attempt = 0
                      AND completed_at IS NULL AND owner_session IS NULL AND due_at <= statement_timestamp()
                ) THEN NULL::jsonb ELSE $4 END, $5, $6)
            """, connection);
        command.Parameters.AddWithValue(id);
        command.Parameters.AddWithValue(token);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)failure ?? DBNull.Value);
        command.Parameters.AddWithValue(NpgsqlDbType.Jsonb, (object?)next?.Body ?? DBNull.Value);
        command.Parameters.AddWithValue((time.GetUtcNow() + (next?.Delay ?? TimeSpan.Zero)).UtcDateTime);
        command.Parameters.AddWithValue(attempt);
        command.Parameters.AddWithValue(NpgsqlDbType.Text, (object?)next?.ReuseReadyQueue ?? DBNull.Value);
        if (await command.ExecuteScalarAsync(ct) is not true)
            throw new InvalidOperationException("Dispatch ownership changed.");
    }
}
