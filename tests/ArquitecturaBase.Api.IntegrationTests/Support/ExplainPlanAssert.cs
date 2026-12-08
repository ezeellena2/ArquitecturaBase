using System.Data.Common;
using System.Text.Json;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// EC-D10: verifica planes reales de PostgreSQL (<c>EXPLAIN (FORMAT JSON)</c>) asegurando que las consultas auditadas
/// utilicen índices y no caigan en <c>Seq Scan</c> sobre tablas sembradas y analizadas.
/// </summary>
public static class ExplainPlanAssert
{
    public static async Task AssertNoSeqScanOnTableAsync<T>(
        ApplicationDbContext dbContext,
        IQueryable<T> query,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(query);

        CapturedSqlCommand captured;
        using (var session = SqlCommandCounterInterceptor.StartCapture())
        {
            _ = await query.ToListAsync(cancellationToken);
            captured = Assert.Single(session.Commands);
        }

        await AssertNoSeqScanAsync(dbContext, captured, tableName, cancellationToken);
    }

    public static async Task AssertNoSeqScanAsync(
        ApplicationDbContext dbContext,
        CapturedSqlCommand capturedCommand,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dbContext);
        ArgumentNullException.ThrowIfNull(capturedCommand);

        var connection = dbContext.Database.GetDbConnection();
        var shouldClose = connection.State != System.Data.ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await AnalyzeTableAsync(connection, tableName, cancellationToken);
            await AssertNoSeqScanAsync(
                connection,
                tableName,
                capturedCommand.CommandText,
                capturedCommand.Parameters,
                cancellationToken);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    public static async Task AnalyzeTableAsync(
        DbConnection connection,
        string tableName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);

        var escaped = tableName.Replace("\"", "\"\"", StringComparison.Ordinal);
        await using var analyze = connection.CreateCommand();
        analyze.CommandText = $"ANALYZE \"{escaped}\";";
        await analyze.ExecuteNonQueryAsync(cancellationToken);
    }

    public static async Task AssertNoSeqScanAsync(
        DbConnection connection,
        string tableName,
        string sql,
        IReadOnlyCollection<CapturedSqlParameter>? parameters = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);

        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN (FORMAT JSON) " + sql;
        if (parameters is not null)
        {
            foreach (var parameter in parameters)
            {
                var dbParam = command is NpgsqlCommand npgsql
                    ? new NpgsqlParameter(parameter.ParameterName, parameter.Value ?? DBNull.Value)
                    : command.CreateParameter();
                dbParam.ParameterName = parameter.ParameterName;
                dbParam.DbType = parameter.DbType;
                dbParam.Value = parameter.Value ?? DBNull.Value;
                command.Parameters.Add(dbParam);
            }
        }

        var json = (string?)await command.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("PostgreSQL EXPLAIN returned no plan.");

        using var document = JsonDocument.Parse(json);
        var rootPlan = document.RootElement[0].GetProperty("Plan");
        var nodes = FlattenNodes(rootPlan).ToArray();

        var touchesTable = nodes.Any(node =>
            (node.TryGetProperty("Relation Name", out var relation)
                && string.Equals(relation.GetString(), tableName, StringComparison.Ordinal))
            || (node.TryGetProperty("Index Name", out var index)
                && index.GetString()?.Contains(tableName, StringComparison.OrdinalIgnoreCase) == true));

        Assert.True(
            touchesTable,
            $"EXPLAIN plan did not reference table '{tableName}'. Plan:{Environment.NewLine}{json}");

        var seqScans = nodes
            .Where(node =>
                node.TryGetProperty("Node Type", out var nodeType)
                && string.Equals(nodeType.GetString(), "Seq Scan", StringComparison.Ordinal)
                && node.TryGetProperty("Relation Name", out var relation)
                && string.Equals(relation.GetString(), tableName, StringComparison.Ordinal))
            .ToArray();

        Assert.True(
            seqScans.Length == 0,
            $"Expected no Seq Scan on '{tableName}', but PostgreSQL planned a Seq Scan:{Environment.NewLine}{json}");
    }

    private static IEnumerable<JsonElement> FlattenNodes(JsonElement node)
    {
        yield return node;

        if (!node.TryGetProperty("Plans", out var children) || children.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        foreach (var child in children.EnumerateArray())
        {
            foreach (var descendant in FlattenNodes(child))
            {
                yield return descendant;
            }
        }
    }
}
