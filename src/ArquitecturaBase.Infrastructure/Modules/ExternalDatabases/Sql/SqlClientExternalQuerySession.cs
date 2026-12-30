using System.Data;
using System.Data.SqlTypes;
using System.Text.Json;
using System.Xml.Linq;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using Microsoft.Data.SqlClient;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal sealed class SqlClientExternalQuerySession(SqlClientExternalDatabaseConnector connector) : IExternalQuerySession
{
    // An offset belongs to a discovery operation in this turn, never to a different user or connection.
    internal static IReadOnlyList<string> Descriptions(Dictionary<string, List<string>> results, ExternalQueryState state) =>
        Page(results.Select(pair => (pair.Key, (List<string>?)pair.Value)), state, state.Described, "columns");

    private static List<string> Page(IEnumerable<(string Name, List<string>? Fields)> entries, ExternalQueryState state,
        HashSet<string> exposed, string key)
    {
        var remaining = 13500;
        var output = new List<string>();
        foreach (var (name, fields) in entries)
        {
            var cursor = key + ":" + name;
            var start = state.Offsets.GetValueOrDefault(cursor);
            var size = JsonSerializer.SerializeToUtf8Bytes(name).Length + 6;
            var count = 0;
            if (fields is not null)
            {
                foreach (var field in fields.Skip(start))
                {
                    var bytes = JsonSerializer.SerializeToUtf8Bytes(field).Length;
                    if (size + bytes > remaining) break;
                    size += bytes;
                    count++;
                }
            }
            if (size > remaining || fields is not null && count == 0)
            {
                output.Add("Partial metadata. Request remaining names separately.");
                break;
            }
            exposed.Add(name);
            var partial = fields?.Count > start + count;
            output.Add(fields is null ? name : $"{name} ({string.Join(", ", fields.Skip(start).Take(count))})" +
                (partial ? " [partial columns; repeat describe for this table]" : ""));
            if (partial)
            {
                state.Offsets[cursor] = start + count;
                break;
            }
            state.Offsets.Remove(cursor);
            remaining -= size;
        }
        return output;
    }

    // XML parameters also work on databases with a pre-OPENJSON compatibility level.
    private const string Search = """
        SELECT s.name + N'.' + o.name
        FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
        CROSS APPLY (
            SELECT TOP (1) CASE WHEN o.name = terms.term THEN 0 WHEN CHARINDEX(terms.term, o.name) = 1 THEN 1 ELSE 2 END AS priority
            FROM (SELECT n.value('.', 'nvarchar(257)') AS term FROM @names.nodes('/names/n') AS t(n)) AS terms
            WHERE CHARINDEX(terms.term, o.name COLLATE Latin1_General_CI_AI) > 0
            ORDER BY priority
        ) AS matches
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0
            AND s.name NOT IN (N'sys', N'INFORMATION_SCHEMA')
            AND CHARINDEX(N'.', o.name) = 0 AND CHARINDEX(N'.', s.name) = 0
            AND HAS_PERMS_BY_NAME(QUOTENAME(s.name) + N'.' + QUOTENAME(o.name), 'OBJECT', 'SELECT') = 1
        ORDER BY matches.priority, LEN(o.name), o.name, s.name
        OFFSET @skip ROWS
        """;

    private const string Describe = """
        SELECT s.name + N'.' + o.name, fields.column_name, fields.type_name, fields.reference_name
        FROM sys.objects AS o JOIN sys.schemas AS s ON s.schema_id = o.schema_id
        CROSS APPLY (
            SELECT c.name AS column_name, c.column_id, TYPE_NAME(c.user_type_id) AS type_name,
                OBJECT_SCHEMA_NAME(f.referenced_object_id) + N'.' + OBJECT_NAME(f.referenced_object_id) + N'.'
                    + COL_NAME(f.referenced_object_id, f.referenced_column_id) AS reference_name
            FROM sys.columns AS c LEFT JOIN sys.foreign_key_columns AS f
                ON f.parent_object_id = c.object_id AND f.parent_column_id = c.column_id
            WHERE c.object_id = o.object_id
        ) AS fields
        WHERE o.type IN ('U', 'V') AND o.is_ms_shipped = 0 AND s.name + N'.' + o.name IN
            (SELECT n.value('.', 'nvarchar(257)') FROM @names.nodes('/names/n') AS t(n))
        ORDER BY s.name, o.name, fields.column_id;
        """;

    public Task<Result<IReadOnlyList<string>>> SearchAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        IReadOnlyList<string> terms, CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<string>>(connection, async (command, token) =>
        {
            command.CommandText = Search;
            var key = AddNames(command, terms);
            var skip = state.Offsets.GetValueOrDefault(key);
            command.Parameters.Add("@skip", SqlDbType.Int).Value = skip;
            await using var reader = await command.ExecuteReaderAsync(token);
            var results = new List<string>();
            var bytes = 0;
            while (await reader.ReadAsync(token))
            {
                var name = reader.GetString(0);
                bytes += JsonSerializer.SerializeToUtf8Bytes(name).Length + 1;
                if (bytes > ExternalQueryState.ResultBytes - 512)
                {
                    state.Offsets[key] = skip + results.Count;
                    results.Add("Partial names. Repeat search with the same terms for more.");
                    return results;
                }
                results.Add(name);
                state.Discovered.Add(name);
            }
            state.Offsets.Remove(key);
            return results;
        }, cancellationToken);

    public Task<Result<IReadOnlyList<string>>> DescribeAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        IReadOnlyList<string> names, CancellationToken cancellationToken) =>
        RunAsync<IReadOnlyList<string>>(connection, async (command, token) =>
        {
            command.CommandText = Describe;
            AddNames(command, names.Where(state.Discovered.Contains));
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

    private static string AddNames(SqlCommand command, IEnumerable<string> values)
    {
        var xml = new XElement("names", values.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(value => new XElement("n", value))).ToString(SaveOptions.DisableFormatting);
        command.Parameters.Add("@names", SqlDbType.Xml).Value = xml;
        return xml;
    }

    public Task<Result<ExternalQueryResult>> QueryAsync(ExternalDatabaseTestRow connection, ExternalQueryState state,
        string sql, CancellationToken cancellationToken)
    {
        state.RetryHint = null;
        if (!ExternalSqlGuard.Allows(sql, state.Described))
        {
            state.RetryHint = "Retry one read-only SELECT. Use exact described schema.table names, no hints or external sources.";
            return Task.FromResult(Result.Failure<ExternalQueryResult>(ExternalDatabaseErrors.Unavailable));
        }

        return RunAsync<ExternalQueryResult>(connection, async (command, token) =>
        {
            // No commit. Disposal rolls back this SQL Server transaction even on cancellation.
            await using var transaction = (SqlTransaction)await command.Connection!.BeginTransactionAsync(token);
            command.Transaction = transaction;
            command.CommandText = """
                SET ROWCOUNT @maxRows;
                SET LOCK_TIMEOUT 2500;
                SET DEADLOCK_PRIORITY LOW;
                SET QUOTED_IDENTIFIER ON;
                EXEC sys.sp_executesql @statement;
                """;
            // Every row consumes at least one byte. Read one more to detect a partial result.
            command.Parameters.Add("@maxRows", SqlDbType.Int).Value = ExternalQueryState.ResultBytes + 1;
            command.Parameters.Add("@statement", SqlDbType.NVarChar, -1).Value = sql;
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SequentialAccess, token);
            if (reader.FieldCount < 1) return null;

            var columns = Enumerable.Range(0, reader.FieldCount).Select(reader.GetName).ToArray();
            var rows = new List<object?[]>();
            var buffer = new char[ExternalQueryState.ResultBytes + 1];
            var remaining = ExternalQueryState.ResultBytes;
            while (await reader.ReadAsync(token))
            {
                var row = new object?[reader.FieldCount];
                for (var index = 0; index < row.Length; index++)
                {
                    if (await reader.IsDBNullAsync(index, token))
                    {
                        continue;
                    }

                    if (reader.GetFieldType(index) == typeof(byte[]))
                    {
                        state.RetryHint = "Retry without binary columns.";
                        return null;
                    }
                    if (reader.GetFieldType(index) == typeof(string))
                    {
                        var count = (int)reader.GetChars(index, 0, buffer, 0, buffer.Length);
                        if (count > remaining) return new(columns, rows, true);
                        row[index] = new string(buffer, 0, count);
                        remaining -= count;
                    }
                    else
                    {
                        row[index] = reader.GetValue(index);
                    }
                }

                remaining -= row.Length;
                if (remaining < 0) return new(columns, rows, true);
                rows.Add(row);
            }

            return new(columns, rows, false);
        }, cancellationToken, state);
    }

    private async Task<Result<T>> RunAsync<T>(ExternalDatabaseTestRow connection, Func<SqlCommand, CancellationToken, Task<T?>> read,
        CancellationToken cancellationToken, ExternalQueryState? state = null) where T : class
    {
        try
        {
            var opened = await connector.OpenAsync(connection, cancellationToken);
            if (opened.IsFailure)
            {
                return opened.Error;
            }

            await using var database = opened.Value;
            await using var command = database.CreateCommand();
            command.CommandTimeout = connection.Target.CommandTimeoutSeconds;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(command.CommandTimeout));
            var value = await read(command, deadline.Token);
            return value is null ? ExternalDatabaseErrors.Unavailable : value;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            if (state is not null) state.RetryHint = "Retry with a narrower date range or simpler query. The previous one timed out.";
            return ExternalDatabaseErrors.Unavailable;
        }
        catch (SqlException ex) when (state is not null && !cancellationToken.IsCancellationRequested)
        {
            state.RetryHint = ex.Number switch
            {
                207 or 208 or 4104 => "Retry after checking the described table, column names and aliases.",
                245 or 8114 or 8115 or 8134 => "Retry with corrected types, conversions or division.",
                8120 => "Retry with the correct GROUP BY and aggregates.",
                -2 or 1222 => "Retry with a smaller range or simpler query. The previous one timed out.",
                102 or 156 or 174 or 195 or 209 or 213 or 241 or 242 or 257 or 306 or 402 or 8116 or 8124 =>
                    $"Retry with corrected SQL. SQL Server error number {ex.Number}.",
                _ => null
            };
            return ExternalDatabaseErrors.Unavailable;
        }
        catch (Exception exception) when (exception is SqlException or SqlTypeException or InvalidOperationException
            or IOException or UnauthorizedAccessException or OverflowException or InvalidCastException or ArgumentException)
        {
            // SqlClient diagnostics may contain data, query text or server details.
            cancellationToken.ThrowIfCancellationRequested();
            return ExternalDatabaseErrors.Unavailable;
        }
    }
}
