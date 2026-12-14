using System.Data.Common;
using System.Text.Json;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.Support;

/// <summary>
/// R3, sin JSON ni tablas enteras al leer (paso 16 de la revisión integral del 12/12): cuántas filas lee PostgreSQL para las
/// lecturas de un pedido y cuántas le entrega a .NET. Vuelve a correr cada SELECT capturado con <c>EXPLAIN (ANALYZE)</c>, con sus
/// parámetros, el JIT y <c>enable_seqscan</c> apagados (como R1: una tabla chica no se recorre entera porque sí) y en una
/// transacción que se deshace. Lee de cada recorrido de una tabla lo que devuelve y lo que descarta su filtro, por todas sus
/// vueltas, y de la sentencia lo que entrega. Una lectura que crece con lo que la pantalla no
/// muestra (las opciones de otro catálogo, el historial de respuestas) aparece al medir la misma pantalla a dos volúmenes.
/// </summary>
public static class RowReadBudget
{
    public static async Task<RowsRead> MeasureAsync(DbConnection connection, IEnumerable<CapturedSqlCommand> commands,
        CancellationToken cancellationToken = default)
    {
        var statements = await MeasureStatementsAsync(connection, commands, cancellationToken);
        return new(statements.Sum(statement => statement.Rows.Returned), statements.Sum(statement => statement.Rows.Read));
    }

    /// <summary>Lo mismo, sentencia por sentencia, para decir cuál crece.</summary>
    public static async Task<IReadOnlyList<StatementRows>> MeasureStatementsAsync(DbConnection connection,
        IEnumerable<CapturedSqlCommand> commands, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(commands);

        var statements = new List<StatementRows>();
        foreach (var command in commands.Where(QueryPlanAssert.IsPlannableRead))
        {
            using var plan = await ExplainAsync(connection, command, cancellationToken);
            var root = plan.RootElement[0].GetProperty("Plan");
            var returned = Rows(root, "Actual Rows") * Rows(root, "Actual Loops");
            // Un recorrido de una tabla, de cualquier tipo: el índice de un Bitmap no nombra la tabla y no se cuenta dos veces.
            var tables = Nodes(root).Where(node => node.TryGetProperty("Relation Name", out _))
                .GroupBy(node => node.GetProperty("Relation Name").GetString()!, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => (long)Math.Round(group.Sum(node =>
                    (Rows(node, "Actual Rows") + Rows(node, "Rows Removed by Filter") + Rows(node, "Rows Removed by Index Recheck"))
                    * Rows(node, "Actual Loops"))), StringComparer.Ordinal);
            statements.Add(new(command.CommandText, new((long)Math.Round(returned), tables.Values.Sum()), tables));
        }

        return statements;
    }

    private static async Task<JsonDocument> ExplainAsync(DbConnection connection, CapturedSqlCommand command, CancellationToken cancellationToken)
    {
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var jit = connection.CreateCommand())
        {
            jit.Transaction = transaction;
            jit.CommandText = "SET LOCAL enable_seqscan = off; SET LOCAL jit = off";
            await jit.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var explain = connection.CreateCommand();
        explain.Transaction = transaction;
        explain.CommandText = "EXPLAIN (ANALYZE, TIMING OFF, FORMAT JSON) " + command.CommandText;
        foreach (var parameter in command.Parameters)
        {
            explain.Parameters.Add(parameter.Original?.Clone() ?? new NpgsqlParameter(parameter.ParameterName, parameter.Value ?? DBNull.Value));
        }

        var json = (string?)await explain.ExecuteScalarAsync(cancellationToken)
            ?? throw new InvalidOperationException("PostgreSQL EXPLAIN returned no plan.");
        await transaction.RollbackAsync(cancellationToken);
        return JsonDocument.Parse(json);
    }

    private static double Rows(JsonElement node, string property) =>
        node.TryGetProperty(property, out var value) ? value.GetDouble() : 0;

    private static IEnumerable<JsonElement> Nodes(JsonElement node) =>
        node.TryGetProperty("Plans", out var children) && children.ValueKind == JsonValueKind.Array
            ? [node, .. children.EnumerateArray().SelectMany(Nodes)]
            : [node];
}

/// <summary>Las filas que una lectura le entrega a .NET y las que PostgreSQL recorre para darlas.</summary>
public sealed record RowsRead(long Returned, long Read);

/// <summary>Las filas de una sentencia, y las que recorre de cada tabla.</summary>
public sealed record StatementRows(string Sql, RowsRead Rows, IReadOnlyDictionary<string, long> Tables);
