using System.Data;
using System.Globalization;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using Microsoft.Data.SqlClient;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal sealed class SqlAssistantDatabaseQuery(ExternalDatabaseTargetPolicy destinations, ExternalDatabasesKeyRing passwords)
    : IAssistantDatabaseQuery
{
    public async Task<Result<AssistantQueryResult>> ReadAsync(ExternalDatabaseTestRow snapshot, AssistantQuery query, CancellationToken cancellationToken)
    {
        var source = query.Dataset;
        if (source.ConnectionId != snapshot.Id || query.Limit is < 1 or > 20 ||
            query.Fields.Concat(query.Filters.Select(f => f.Field)).Append(source.Key).Any(field => !source.Fields.Contains(field, StringComparer.Ordinal)))
            return ExternalDatabaseErrors.Unavailable;

        var destination = await destinations.ResolveAsync(snapshot.Target, cancellationToken);
        if (destination.IsFailure) return destination.Error;
        using var secret = passwords.Open(snapshot.Id, snapshot.Password);
        if (secret is null) return ExternalDatabaseErrors.AuthenticationFailed;
        using var pinned = snapshot.ServerCertificate is { } certificate ? PinnedServerCertificateFile.Write(certificate) : null;
        var options = SqlClientExternalDatabaseConnector.BuildConnectionOptions(snapshot.Target, destination.Value, pinned?.Path);
        options.Pooling = false;
        await using var connection = new SqlConnection(options.ConnectionString, new SqlCredential(snapshot.Target.SqlUserName, secret));
        try
        {
            await connection.OpenAsync(cancellationToken);
            var timeout = Math.Min(10, snapshot.Target.CommandTimeoutSeconds);
            var table = $"{Quote(source.Schema)}.{Quote(source.Table)}";
            var columns = await ColumnsAsync(connection, table, timeout, cancellationToken);
            if (!source.Fields.All(columns.ContainsKey)) return ExternalDatabaseErrors.Unavailable;
            await using var command = connection.CreateCommand();
            command.CommandTimeout = timeout;
            var where = new List<string>();
            foreach (var filter in query.Filters)
            {
                var op = filter.Op switch { "eq" => "=", "contains" => "LIKE", "gt" => ">", "lt" => "<", _ => null };
                var parameter = AddValue(command, filter, columns[filter.Field]);
                if (op is null || parameter is null) return ExternalDatabaseErrors.Unavailable;
                where.Add($"{Quote(filter.Field)} {op} {parameter}" + (filter.Op == "contains" ? " ESCAPE '~'" : ""));
            }
            var predicate = where.Count == 0 ? "" : " WHERE " + string.Join(" AND ", where);
            if (!query.Count)
                command.Parameters.Add("@take", SqlDbType.Int).Value = query.Limit + 1;
            command.CommandText = SelectStatement(query, table, predicate);

            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<string[]>();
            while (await reader.ReadAsync(cancellationToken))
            {
                if (rows.Count == query.Limit) return new AssistantQueryResult([..rows], true);
                var row = new string[reader.FieldCount];
                for (var i = 0; i < row.Length; i++)
                {
                    var value = reader.GetValue(i) switch
                    {
                        DBNull => "—",
                        DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                        var data => Convert.ToString(data, CultureInfo.InvariantCulture)!.Trim()
                    };
                    row[i] = value.ReplaceLineEndings(" ");
                }
                rows.Add(row);
            }
            return new AssistantQueryResult([..rows], false);
        }
        catch (SqlException) { return ExternalDatabaseErrors.Unavailable; }
        catch (OverflowException) { return ExternalDatabaseErrors.Unavailable; }
    }

    // Only catalog identifiers and fixed operators enter the statement. All values are bound separately.
    private static string SelectStatement(AssistantQuery query, string table, string predicate) =>
        query.Count ? $"SELECT COUNT_BIG(*) FROM {table}{predicate}" :
            $"SELECT TOP (@take) {string.Join(", ", query.Fields.Select(Quote))} FROM {table}{predicate} ORDER BY {Quote(query.Dataset.Key)}";

    private static string Quote(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";

    private static async Task<Dictionary<string, string>> ColumnsAsync(SqlConnection connection, string table, int timeout, CancellationToken ct)
    {
        const string metadata = """
            SELECT c.name, TYPE_NAME(c.system_type_id) FROM sys.columns c JOIN sys.objects o ON c.object_id = o.object_id
            WHERE o.object_id = OBJECT_ID(@table) AND o.type IN ('U','V') AND o.is_ms_shipped = 0
              AND HAS_PERMS_BY_NAME(@table, 'OBJECT', 'SELECT') = 1
              AND TYPE_NAME(c.system_type_id) IN ('int','smallint','bigint','tinyint','decimal','numeric','bit','date','char','varchar','nchar','nvarchar')
              AND c.max_length BETWEEN 1 AND 512
            """;
        await using var command = new SqlCommand(metadata, connection) { CommandTimeout = timeout };
        command.Parameters.Add("@table", SqlDbType.NVarChar, 520).Value = table;
        await using var reader = await command.ExecuteReaderAsync(ct);
        var columns = new Dictionary<string, string>(StringComparer.Ordinal);
        while (await reader.ReadAsync(ct)) columns.Add(reader.GetString(0), reader.GetString(1));
        return columns;
    }

    private static string? AddValue(SqlCommand command, AssistantFilter filter, string type)
    {
        var name = "@p" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
        var value = filter.Value;
        if (type is "varchar" or "nvarchar" or "char" or "nchar")
        {
            if (filter.Op == "contains")
                value = string.Concat("%", value.Replace("~", "~~", StringComparison.Ordinal).Replace("%", "~%", StringComparison.Ordinal)
                    .Replace("_", "~_", StringComparison.Ordinal).Replace("[", "~[", StringComparison.Ordinal), "%");
            command.Parameters.Add(name, type is "varchar" or "char" ? SqlDbType.VarChar : SqlDbType.NVarChar, 250).Value = value;
        }
        else if (filter.Op == "contains") return null;
        else if (type == "date" && DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            command.Parameters.Add(name, SqlDbType.Date).Value = date;
        else if (type != "date" && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
            command.Parameters.Add(name, SqlDbType.Decimal).Value = number;
        else return null;
        return name;
    }
}
