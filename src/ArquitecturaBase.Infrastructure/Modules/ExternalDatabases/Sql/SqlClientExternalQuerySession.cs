using System.Data;
using System.Data.SqlTypes;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using Microsoft.Data.SqlClient;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal sealed class SqlClientExternalQuerySession(SqlClientExternalDatabaseConnector connector) : IExternalQuerySession
{
    private const int MaxRows = 100;
    private const int MaxCharacters = 1200;

    internal static IReadOnlyList<string> Descriptions(Dictionary<string, List<string>> results, ExternalQueryState state) =>
        BoundMetadata(results.Select(pair => (pair.Key, (List<string>?)pair.Value)), state.Described);

    // Reserve room for the receipt and a continuation hint within the tool's 16 KiB budget.
    private static List<string> BoundMetadata(IEnumerable<(string Name, List<string>? Fields)> entries, HashSet<string> exposed)
    {
        var remaining = 13500;
        var output = new List<string>();
        foreach (var (name, fields) in entries)
        {
            var size = JsonSerializer.SerializeToUtf8Bytes(name).Length + 6;
            var count = 0;
            if (fields is not null)
            {
                foreach (var field in fields.Take(250))
                {
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(field).Length;
                    if (size + bytes > remaining) break;
                    size += bytes;
                    count++;
                }
            }
            if (size > remaining || fields is not null && count == 0)
            {
                output.Add("Partial metadata. Request fewer names.");
                break;
            }
            exposed.Add(name);
            var partial = fields?.Count > count;
            output.Add(fields is null ? name : $"{name} ({string.Join(", ", fields.Take(count))})" +
                (partial ? " [partial columns or tables; describe remaining tables separately]" : ""));
            if (partial) break;
            remaining -= size;
        }
        return output;
    }

    // Batch all terms in a single round trip through the tunnel. Never return a multipart or system name.
    private const string Search = """
        SELECT DISTINCT found.name
        FROM (VALUES (@a), (@b), (@c), (@d), (@e)) AS terms(term)
        CROSS APPLY (
            SELECT TOP (12) s.name + N'.' + o.name AS name
            FROM sys.objects AS o JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND s.name NOT IN (N'sys', N'INFORMATION_SCHEMA')
                AND CHARINDEX(N'.', o.name) = 0 AND CHARINDEX(N'.', s.name) = 0
                AND CHARINDEX(terms.term, o.name COLLATE Latin1_General_CI_AI) > 0
                AND HAS_PERMS_BY_NAME(QUOTENAME(s.name) + N'.' + QUOTENAME(o.name), 'OBJECT', 'SELECT') = 1
            ORDER BY CASE WHEN o.name = terms.term THEN 0 WHEN CHARINDEX(terms.term, o.name) = 1 THEN 1 ELSE 2 END,
                LEN(o.name), o.name, s.name
        ) AS found
        ORDER BY found.name;
        """;

    private const string Describe = """
        SELECT s.name + N'.' + o.name, fields.column_name, fields.type_name, fields.reference_name
        FROM sys.objects AS o JOIN sys.schemas AS s ON s.schema_id = o.schema_id
        CROSS APPLY (
            SELECT TOP (251) c.name AS column_name, c.column_id, TYPE_NAME(c.user_type_id) AS type_name,
                OBJECT_SCHEMA_NAME(f.referenced_object_id) + N'.' + OBJECT_NAME(f.referenced_object_id) + N'.'
                    + COL_NAME(f.referenced_object_id, f.referenced_column_id) AS reference_name
            FROM sys.columns AS c LEFT JOIN sys.foreign_key_columns AS f
                ON f.parent_object_id = c.object_id AND f.parent_column_id = c.column_id
            WHERE c.object_id = o.object_id
            ORDER BY c.column_id
        ) AS fields
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND s.name + N'.' + o.name IN (@a, @b, @c, @d, @e)
        ORDER BY s.name, o.name, fields.column_id;
        """;

    public Task<IReadOnlyList<string>?> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        IReadOnlyList<string> terms, CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<string>>(connection, async (command, token) =>
        {
            command.CommandText = Search;
            AddParameters(command, terms.Where(term => !string.IsNullOrWhiteSpace(term) && term.Length <= 80));
            await using var reader = await command.ExecuteReaderAsync(token);
            var results = new List<string>();
            while (await reader.ReadAsync(token))
            {
                results.Add(reader.GetString(0));
            }

            return BoundMetadata(results.Select(name => (name, (List<string>?)null)), state.Discovered);
        }, cancellationToken);

    public Task<IReadOnlyList<string>?> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        IReadOnlyList<string> names, CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<string>>(connection, async (command, token) =>
        {
            command.CommandText = Describe;
            AddParameters(command, names.Where(state.Discovered.Contains));
            await using var reader = await command.ExecuteReaderAsync(token);
            var results = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            while (await reader.ReadAsync(token))
            {
                var name = reader.GetString(0);
                if (!state.Discovered.Contains(name))
                {
                    continue;
                }

                if (!results.TryGetValue(name, out var fields))
                {
                    fields = [];
                    results.Add(name, fields);
                }

                var reference = reader.IsDBNull(3) ? "" : " -> " + reader.GetString(3);
                fields.Add($"{reader.GetString(1)} {reader.GetValue(2)}{reference}");
            }

            return Descriptions(results, state);
        }, cancellationToken);

    private static void AddParameters(SqlCommand command, IEnumerable<string> values)
    {
        using var input = values.Distinct(StringComparer.Ordinal).GetEnumerator();
        foreach (var parameter in new[] { "@a", "@b", "@c", "@d", "@e" })
        {
            command.Parameters.Add(parameter, SqlDbType.NVarChar, 257).Value = input.MoveNext() ? input.Current : DBNull.Value;
        }
    }

    public Task<ExternalQueryResult?> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        string sql, CancellationToken cancellationToken)
    {
        if (!ExternalSqlGuard.Allows(sql, state.Described))
        {
            return Task.FromResult<ExternalQueryResult?>(null);
        }

        return RunAsync<ExternalQueryResult>(connection, async (command, token) =>
        {
            // No commit. Disposal rolls back this SQL Server transaction even on cancellation.
            await using var transaction = (SqlTransaction)await command.Connection!.BeginTransactionAsync(token);
            command.Transaction = transaction;
            command.CommandText = """
                SET LOCK_TIMEOUT 2500;
                SET DEADLOCK_PRIORITY LOW;
                SET ROWCOUNT @limit;
                SET QUOTED_IDENTIFIER ON;
                EXEC sys.sp_executesql @statement;
                """;
            command.Parameters.Add("@limit", SqlDbType.Int).Value = MaxRows + 1;
            command.Parameters.Add("@statement", SqlDbType.NVarChar, -1).Value = sql;
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, token);
            if (reader.FieldCount is < 1 or > 50)
            {
                return null;
            }

            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<object?[]>();
            var buffer = new char[MaxCharacters + 1];
            var truncated = false;
            while (await reader.ReadAsync(token))
            {
                if (rows.Count == MaxRows)
                {
                    return new(columns, rows, true);
                }

                var row = new object?[reader.FieldCount];
                for (var index = 0; index < row.Length; index++)
                {
                    if (await reader.IsDBNullAsync(index, token))
                    {
                        continue;
                    }

                    if (reader.GetFieldType(index) == typeof(byte[])) return null;
                    if (reader.GetFieldType(index) == typeof(string))
                    {
                        var count = (int)reader.GetChars(index, 0, buffer, 0, buffer.Length);
                        truncated |= count > MaxCharacters;
                        var end = char.IsHighSurrogate(buffer[MaxCharacters - 1]) ? MaxCharacters - 1 : MaxCharacters;
                        row[index] = count > MaxCharacters ? new string(buffer, 0, end) + "…" : new string(buffer, 0, count);
                    }
                    else
                    {
                        row[index] = reader.GetValue(index);
                    }
                }

                rows.Add(row);
            }

            return new(columns, rows, truncated);
        }, cancellationToken);
    }

    private async Task<T?> RunAsync<T>(ExternalDatabaseTestRow connection, Func<SqlCommand, CancellationToken, Task<T?>> read,
        CancellationToken cancellationToken) where T : class
    {
        try
        {
            var opened = await connector.OpenAsync(connection, cancellationToken);
            if (opened.IsFailure)
            {
                return null;
            }

            await using var database = opened.Value;
            await using var command = database.CreateCommand();
            command.CommandTimeout = connection.Target.CommandTimeoutSeconds;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(command.CommandTimeout));
            return await read(command, deadline.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception exception) when (exception is SqlException or SqlTypeException or InvalidOperationException
            or IOException or UnauthorizedAccessException or OverflowException or InvalidCastException or ArgumentException)
        {
            // SqlClient diagnostics may contain data, query text or server details.
            cancellationToken.ThrowIfCancellationRequested();
            return null;
        }
    }
}
