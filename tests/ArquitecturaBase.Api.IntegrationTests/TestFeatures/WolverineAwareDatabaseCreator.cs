using Microsoft.EntityFrameworkCore.Storage;
using Npgsql.EntityFrameworkCore.PostgreSQL.Storage.Internal;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures;

/// <summary>
/// EnsureCreated del modelo de prueba sin contar el esquema de Wolverine, que lo crea al arrancar el host (ADR 0039). Para
/// Npgsql cualquier tabla cuenta, y un test que crea el esquema después de arrancar su host no tendría las nuestras. Es la
/// consulta de Npgsql 10.0.3 con ese esquema excluido; las migraciones no la usan.
/// </summary>
internal sealed class WolverineAwareDatabaseCreator(
    RelationalDatabaseCreatorDependencies dependencies,
    INpgsqlRelationalConnection connection,
    IRawSqlCommandBuilder rawSqlCommandBuilder)
    : NpgsqlDatabaseCreator(dependencies, connection, rawSqlCommandBuilder)
{
    private const string HasModelTables = """
        SELECT EXISTS (
            SELECT 1
            FROM pg_class AS cls
            JOIN pg_namespace AS ns ON ns.oid = cls.relnamespace
            WHERE cls.relkind IN ('r', 'v', 'm', 'f', 'p')
              AND ns.nspname NOT IN ('pg_catalog', 'information_schema', 'wolverine')
              AND NOT EXISTS (
                  SELECT 1 FROM pg_depend
                  WHERE classid = 'pg_class'::regclass AND objid = cls.oid AND deptype IN ('e', 'x')))
        """;

    public override bool HasTables()
    {
        var current = Dependencies.Connection;
        current.Open();
        try
        {
            using var command = current.DbConnection.CreateCommand();
            command.CommandText = HasModelTables;
            command.Transaction = current.CurrentTransaction?.GetDbTransaction();
            return (bool)command.ExecuteScalar()!;
        }
        finally
        {
            current.Close();
        }
    }

    public override async Task<bool> HasTablesAsync(CancellationToken cancellationToken = default)
    {
        var current = Dependencies.Connection;
        await current.OpenAsync(cancellationToken);
        try
        {
            await using var command = current.DbConnection.CreateCommand();
            command.CommandText = HasModelTables;
            command.Transaction = current.CurrentTransaction?.GetDbTransaction();
            return (bool)(await command.ExecuteScalarAsync(cancellationToken))!;
        }
        finally
        {
            await current.CloseAsync();
        }
    }
}
