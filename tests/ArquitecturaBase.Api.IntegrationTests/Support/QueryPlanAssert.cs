using System.Data.Common;
using System.Text.Json;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// R1, índices para lo que crece: con <c>enable_seqscan</c> apagado, en una transacción que se deshace, PostgreSQL sólo
/// planea un <c>Seq Scan</c> si ningún índice sirve a la sentencia (columna líder, orden o predicado parcial). Así el plan
/// muestra la falta de índice sin sembrar volumen. Las tablas que se leen enteras a propósito, chicas y fijas, las nombra
/// quien llama.
/// </summary>
public static class QueryPlanAssert
{
    /// <summary>Si la sentencia es una lectura que se puede planear sola: un SELECT o un WITH, sin otra sentencia detrás.</summary>
    public static bool IsPlannableRead(CapturedSqlCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var text = string.Join('\n', command.CommandText.Split('\n')
            .Where(line => !line.TrimStart().StartsWith("--", StringComparison.Ordinal))).Trim();
        var body = text.TrimEnd(';');

        return (body.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase) || body.StartsWith("WITH", StringComparison.OrdinalIgnoreCase))
            && !body.Contains(';', StringComparison.Ordinal);
    }

    /// <summary>
    /// Las tablas que la sentencia recorre sin índice, fuera de <paramref name="wholeTables"/>, con el filtro del recorrido.
    /// </summary>
    public static async Task<IReadOnlyList<UnindexedScan>> FindUnindexedScansAsync(
        DbConnection connection,
        CapturedSqlCommand command,
        IReadOnlySet<string> wholeTables,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(wholeTables);

        string json;
        await using (var transaction = await connection.BeginTransactionAsync(cancellationToken))
        {
            await using (var settings = connection.CreateCommand())
            {
                settings.Transaction = transaction;
                settings.CommandText = "SET LOCAL enable_seqscan = off; SET LOCAL jit = off";
                await settings.ExecuteNonQueryAsync(cancellationToken);
            }

            await using var explain = connection.CreateCommand();
            explain.Transaction = transaction;
            explain.CommandText = "EXPLAIN (FORMAT JSON) " + command.CommandText;
            foreach (var parameter in command.Parameters)
            {
                explain.Parameters.Add(parameter.Original?.Clone()
                    ?? new NpgsqlParameter(parameter.ParameterName, parameter.Value ?? DBNull.Value));
            }

            json = (string?)await explain.ExecuteScalarAsync(cancellationToken)
                ?? throw new InvalidOperationException("PostgreSQL EXPLAIN returned no plan.");
            await transaction.RollbackAsync(cancellationToken);
        }

        using var document = JsonDocument.Parse(json);
        return
        [
            .. Nodes(document.RootElement[0].GetProperty("Plan"))
                .Where(node => node.GetProperty("Node Type").GetString() == "Seq Scan"
                    && node.TryGetProperty("Relation Name", out var relation)
                    && !wholeTables.Contains(relation.GetString()!))
                .Select(node => new UnindexedScan(
                    node.GetProperty("Relation Name").GetString()!,
                    node.TryGetProperty("Filter", out var filter) ? filter.GetString() : null))
                .Distinct(),
        ];
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement node)
    {
        yield return node;

        if (node.TryGetProperty("Plans", out var children))
        {
            foreach (var descendant in children.EnumerateArray().SelectMany(Nodes))
            {
                yield return descendant;
            }
        }
    }
}

/// <summary>Un recorrido entero de <paramref name="Table"/>, con el filtro que aplica fila por fila si tiene uno.</summary>
public sealed record UnindexedScan(string Table, string? Filter);
