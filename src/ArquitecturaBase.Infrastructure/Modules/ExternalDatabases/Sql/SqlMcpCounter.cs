using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using Microsoft.Data.SqlClient;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

/// <summary>One selected connection, one private stdio session and one read. No remote MCP URL.</summary>
internal sealed class SqlMcpCounter(ExternalDatabaseTargetPolicy destinations, ExternalDatabasesKeyRing passwords)
    : ISqlMcpCounter, ISqlMcpReader, IDisposable
{
    private static readonly JsonDocumentOptions strict = new() { MaxDepth = 24, AllowDuplicateProperties = false };
    private readonly SemaphoreSlim slot = new(1, 1);

    public async Task<long?> CountAsync(ExternalDatabaseTestRow source, SqlMcpCatalog catalog, SqlMcpCountRequest request,
        CancellationToken cancellationToken)
    {
        if (catalog.Entities.Count != 0 || (request.Field is null) != (request.Value is null) ||
            request.Field is { } name && !catalog.Filters.ContainsKey(name)) return null;
        var args = new Dictionary<string, string> { ["entity"] = "Published", ["function"] = "count", ["field"] = "*" };
        if (request.Field is not null)
            args["filter"] = string.Create(CultureInfo.InvariantCulture, $"{catalog.Filters[request.Field]} eq {request.Value}");
        var result = await ExecuteAsync(source, catalog, new("aggregate_records", "Published", JsonSerializer.Serialize(args)), cancellationToken);
        if (result is null) return null;
        try { return ReadCount(result); }
        catch (JsonException) { return null; }
    }

    public async Task<SqlMcpPage?> ReadAsync(ExternalDatabaseTestRow source, SqlMcpCatalog catalog, SqlMcpQuery query,
        CancellationToken cancellationToken)
    {
        if (catalog.Query(query.Tool, query.Arguments) != query) return null;
        var result = await ExecuteAsync(source, catalog, query, cancellationToken);
        if (result is null) return null;
        try { return ReadPage(result, catalog, query); }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }

    private async Task<string?> ExecuteAsync(ExternalDatabaseTestRow source, SqlMcpCatalog catalog, SqlMcpQuery query,
        CancellationToken cancellationToken)
    {
        if (!catalog.Enabled || !catalog.IsValid() || source.Id != catalog.ConnectionId ||
            source.Target.TlsMode != ExternalDatabaseTlsMode.PinnedServerCertificate || source.ServerCertificate is null ||
            !await slot.WaitAsync(0, cancellationToken)) return null;
        try
        {
            var destination = await destinations.ResolveAsync(source.Target, cancellationToken);
            if (destination.IsFailure || !IPAddress.IsLoopback(destination.Value)) return null;
            using var secret = passwords.Open(source.Id, source.Password);
            if (secret is null) return null;
            using var certificate = PinnedServerCertificateFile.Write(source.ServerCertificate);
            var settings = SqlClientExternalDatabaseConnector.BuildConnectionOptions(source.Target, destination.Value, certificate.Path);
            settings.Pooling = false;
            if (catalog.Entities.Count == 0)
            {
                await using var connection = new SqlConnection(settings.ConnectionString, new SqlCredential(source.Target.SqlUserName, secret));
                await connection.OpenAsync(cancellationToken);
                if (!await ValidShapeAsync(connection, catalog, cancellationToken)) return null;
            }
            settings.UserID = source.Target.SqlUserName;
            settings.Password = new NetworkCredential("", secret).Password;
            return await RunAsync(settings.ConnectionString, catalog, query, cancellationToken);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or
            InvalidOperationException or JsonException or KeyNotFoundException or SqlException or FormatException or ArgumentException)
        {
            // SQL and process exceptions can contain installation details. Only report unavailability.
            return null;
        }
        finally { slot.Release(); }
    }

    private static async Task<bool> ValidShapeAsync(SqlConnection connection, SqlMcpCatalog catalog, CancellationToken ct)
    {
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 5;
        command.CommandText = """
            SELECT c.name, c.system_type_id, c.scale, CONVERT(bit, CASE WHEN k.key_ordinal > 0 THEN 1 ELSE 0 END)
            FROM sys.columns c
            LEFT JOIN sys.indexes i ON i.object_id = c.object_id AND i.is_primary_key = 1
            LEFT JOIN sys.index_columns k ON k.object_id = c.object_id AND k.index_id = i.index_id AND k.column_id = c.column_id
            WHERE c.object_id = OBJECT_ID(@source, 'U')
            """;
        command.Parameters.Add("@source", SqlDbType.NVarChar, 256).Value = $"{catalog.Schema}.{catalog.Table}";
        await using var rows = await command.ExecuteReaderAsync(ct);
        var keys = 0;
        var approved = catalog.Filters.Values.Append(catalog.Key).ToHashSet(StringComparer.Ordinal);
        while (await rows.ReadAsync(ct))
        {
            var name = rows.GetString(0);
            if (rows.GetBoolean(3) && (++keys != 1 || name != catalog.Key)) return false;
            if (approved.Remove(name) && (rows.GetByte(1) is not (48 or 52 or 56 or 106 or 108 or 127) || rows.GetByte(2) != 0))
                return false;
        }
        return keys == 1 && approved.Count == 0;
    }

    private static async Task<string?> RunAsync(string connection, SqlMcpCatalog catalog, SqlMcpQuery query, CancellationToken ct)
    {
        var directory = Directory.CreateTempSubdirectory("sql-mcp-");
        var config = Path.Combine(directory.FullName, "dab-config.json");
        try
        {
            await File.WriteAllTextAsync(config, Configuration(catalog, query.Entity), ct);
            var executable = OperatingSystem.IsWindows()
                ? Path.Combine(AppContext.BaseDirectory, "sql-mcp", "Microsoft.DataApiBuilder.exe") : "/opt/sql-mcp/dab";
            var start = new ProcessStartInfo(executable, "start --mcp-stdio role:reader --log-level Warning -c dab-config.json")
            {
                UseShellExecute = false, WorkingDirectory = directory.FullName, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
            };
            start.Environment.Clear();
            foreach (var key in new[] { "DOTNET_ROOT", "SystemRoot", "TEMP", "TMP", "ProgramFiles" })
                if (Environment.GetEnvironmentVariable(key) is { } value) start.Environment[key] = value;
            start.Environment["HOME"] = directory.FullName;
            start.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
            start.Environment["DOTNET_ENVIRONMENT"] = "Development";
            start.Environment["DAB_SQL"] = connection;
            using var process = Process.Start(start);
            if (process is null) return null;
            try
            {
                process.BeginErrorReadLine();
                var init = await RpcAsync(process, 1, "initialize", new
                {
                    protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "count", version = "1" }
                }, ct);
                if (init.GetProperty("serverInfo").GetProperty("version").GetString() != "2.1.7") return null;
                await process.StandardInput.WriteLineAsync("""{"jsonrpc":"2.0","method":"notifications/initialized","params":{}}""".AsMemory(), ct);
                var tools = await RpcAsync(process, 2, "tools/list", new { }, ct);
                var names = tools.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("name").GetString()).Order(StringComparer.Ordinal);
                if (!names.SequenceEqual(["aggregate_records", "describe_entities", "read_records"])) return null;
                using var args = JsonDocument.Parse(query.Arguments, strict);
                var response = await RpcAsync(process, 3, "tools/call", new { name = query.Tool, arguments = args.RootElement }, ct);
                if (response.TryGetProperty("isError", out var error) && error.ValueKind != JsonValueKind.False) return null;
                var content = response.GetProperty("content");
                return content.GetArrayLength() == 1 && content[0].GetProperty("type").GetString() == "text"
                    ? content[0].GetProperty("text").GetString() : null;
            }
            finally
            {
                if (!process.HasExited) process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync(CancellationToken.None);
            }
        }
        finally
        {
            File.Delete(config);
            directory.Delete(recursive: true);
        }
    }

    private static async Task<JsonElement> RpcAsync(Process process, int id, string method, object parameters, CancellationToken ct)
    {
        var request = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params = parameters });
        await process.StandardInput.WriteLineAsync(request.AsMemory(), ct);
        await process.StandardInput.FlushAsync(ct);
        for (var lineNumber = 0; lineNumber < 30; lineNumber++)
        {
            var line = await process.StandardOutput.ReadLineAsync(ct);
            if (line is null || line.Length > 65536) break;
            if (!line.StartsWith('{')) continue;
            using var reply = JsonDocument.Parse(line, strict);
            if (reply.RootElement.GetProperty("id").GetInt32() != id) break;
            return reply.RootElement.GetProperty("result").Clone();
        }
        throw new InvalidOperationException("Unexpected SQL MCP response.");
    }

    internal static long? ReadCount(string body)
    {
        using var doc = JsonDocument.Parse(body, strict);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Any(p => p.Name is not ("entity" or "status" or "result" or "message")) ||
            !root.TryGetProperty("entity", out var entity) || !entity.ValueEquals("Published") ||
            !root.TryGetProperty("status", out var status) || !status.ValueEquals("success") ||
            !root.TryGetProperty("result", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() != 1 ||
            rows[0].ValueKind != JsonValueKind.Object || rows[0].GetPropertyCount() != 1 ||
            !rows[0].TryGetProperty("count", out var count) || count.ValueKind != JsonValueKind.Number ||
            !count.TryGetInt64(out var value) || value < 0) return null;
        return value;
    }

    internal static SqlMcpPage? ReadPage(string body, SqlMcpCatalog catalog, SqlMcpQuery query)
    {
        using var doc = JsonDocument.Parse(body, strict);
        var root = doc.RootElement;
        if (!root.GetProperty("status").ValueEquals("success")) return null;
        var rows = new List<IReadOnlyDictionary<string, string>>();
        if (query is { Tool: "describe_entities", Entity: null })
        {
            foreach (var entry in root.GetProperty("entities").EnumerateArray())
            {
                var name = entry.GetProperty("name").GetString();
                if (name is null || !catalog.Entities.TryGetValue(name, out var columns)) return null;
                rows.Add(new Dictionary<string, string> { [name] = columns });
            }
            return new(rows, true);
        }
        if (query.Entity is not { } entity || !root.GetProperty("entity").ValueEquals(entity)) return null;
        using var args = JsonDocument.Parse(query.Arguments);
        var input = args.RootElement;
        var allowed = catalog.Fields(entity).ToHashSet(StringComparer.Ordinal);
        var result = root.GetProperty("result");
        var complete = true;
        string? aggregate = null;
        if (query.Tool == "read_records")
        {
            complete = !result.TryGetProperty("after", out var after) || after.ValueKind == JsonValueKind.Null;
            result = result.GetProperty("value");
            if (input.TryGetProperty("select", out var select))
                allowed.IntersectWith(select.GetString()!.Split(',', StringSplitOptions.TrimEntries));
        }
        else
        {
            var function = input.GetProperty("function").GetString()!;
            aggregate = !input.TryGetProperty("field", out var field) || field.ValueEquals("*")
                ? function : $"{function}_{field.GetString()}";
            allowed.Clear();
            if (input.TryGetProperty("groupby", out var groups) && groups.GetArrayLength() > 0)
            {
                foreach (var group in groups.EnumerateArray()) allowed.Add(group.GetString()!);
                complete = !result.GetProperty("hasNextPage").GetBoolean();
                result = result.GetProperty("items");
            }
            else if (result.GetArrayLength() != 1) return null;
            allowed.Add(aggregate);
        }
        if (result.GetArrayLength() > (input.TryGetProperty("first", out var first) ? first.GetInt32() : 1)) return null;
        foreach (var row in result.EnumerateArray())
        {
            var projected = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var cell in row.EnumerateObject())
            {
                if (!allowed.Contains(cell.Name) || cell.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object) return null;
                var value = cell.Value.ValueKind == JsonValueKind.Null ? "null" : cell.Value.ToString();
                if (value.Length > 256 || value.Any(char.IsControl)) return null;
                projected.Add(cell.Name, value);
            }
            if (projected.Count == 0 || aggregate is not null && projected.Count != allowed.Count) return null;
            rows.Add(projected);
        }
        return new(rows, complete);
    }

    private static string Configuration(SqlMcpCatalog source, string? selected)
    {
        var tables = source.Entities.Count == 0
            ? new Dictionary<string, string[]> { ["Published"] = [source.Key, .. source.Filters.Values] }
            : source.Entities.Keys.Where(key => selected is null || key == selected).ToDictionary(key => key, source.Fields);
        var entities = tables.ToDictionary(table => table.Key, table => new
        {
            source = new { type = "table", @object = $"{source.Schema}.{(source.Entities.Count == 0 ? source.Table : table.Key)}" },
            permissions = new[] { new { role = "reader", actions = new[] { new { action = "read", fields = new { include = table.Value } } } } }
        });
        return $$"""
        {
          "data-source":{"database-type":"mssql","connection-string":"@env('DAB_SQL')","options":{"set-session-context":false} },
          "runtime":{
            "rest":{"enabled":false,"path":"/api"},
            "graphql":{"enabled":false,"path":"/graphql","allow-introspection":false},
            "mcp":{"enabled":true,"path":"/mcp","dml-tools":{"aggregate-records":true,"execute-entity":false,
                   "create-record":false,"delete-record":false,"update-record":false} },
            "host":{"authentication":{"provider":"Unauthenticated"},"mode":"development","cors":{"origins":[],"allow-credentials":false} },
            "telemetry":{"open-telemetry":{"enabled":false,"endpoint":"@env('OTEL_EXPORTER_OTLP_ENDPOINT')"} }
          },
          "entities":{{JsonSerializer.Serialize(entities)}}
        }
        """;
    }

    public void Dispose() => slot.Dispose();
}
