using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.ArchitectureTests;

// Casos de control para SynchronousPersistenceCallTests: cada tipo de nivel superior representa una infracción deliberada
// o un patrón asíncrono / árbol de expresión permitido. Nunca se ejecutan en tiempo de corrida: sólo se inspecciona su IL.

internal sealed class SyncControlEntity
{
    public Guid Id { get; set; }

    public bool Active { get; set; }
}

internal sealed class SyncExecuteSqlControl
{
    public static int Run(DbContext db, string key) =>
        db.Database.ExecuteSql($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))");
}

internal sealed class SyncExecuteSqlRawControl
{
    public static int Run(DbContext db) =>
        db.Database.ExecuteSqlRaw("SELECT 1");
}

internal sealed class SyncSaveChangesControl : DbContext
{
    public static int Run(SyncSaveChangesControl db) => db.SaveChanges();
}

internal sealed class SyncDbCommandControl
{
    public static int RunNonQuery(IDbCommand command) => command.ExecuteNonQuery();

    public static object? RunScalar(DbCommand command) => command.ExecuteScalar();

    public static IDataReader RunReader(IDbCommand command) => command.ExecuteReader();
}

internal sealed class SyncQueryableOperatorsControl
{
    public static int RunCount(DbContext db) => db.Set<SyncControlEntity>().Count(x => x.Active);

    public static long RunLongCount(IQueryable<SyncControlEntity> query) => query.LongCount();

    public static bool RunAny(IQueryable<SyncControlEntity> query) => query.Any();

    public static bool RunAll(IQueryable<SyncControlEntity> query) => query.All(x => x.Active);

    public static SyncControlEntity RunFirst(IQueryable<SyncControlEntity> query) => query.First();

    public static SyncControlEntity? RunFirstOrDefault(IQueryable<SyncControlEntity> query) => query.FirstOrDefault();

    public static SyncControlEntity RunSingle(IQueryable<SyncControlEntity> query) => query.Single();

    public static SyncControlEntity? RunSingleOrDefault(IQueryable<SyncControlEntity> query) => query.SingleOrDefault();
}

internal sealed class SyncQueryableToListControl
{
    public static List<SyncControlEntity> RunFromChain(DbContext db) =>
        db.Set<SyncControlEntity>().Where(x => x.Active).ToList();

    public static SyncControlEntity[] RunFromVariable(IQueryable<SyncControlEntity> query)
    {
        var filtered = query.Where(x => x.Active);
        return filtered.ToArray();
    }
}

internal sealed class AsyncAndExpressionTreeAllowedControl
{
    public static async Task<int> RunAsync(DbContext db, DbCommand command, CancellationToken ct)
    {
        await db.Database.ExecuteSqlAsync($"SELECT 1", ct);
        await db.Database.ExecuteSqlRawAsync("SELECT 1", ct);
        await db.SaveChangesAsync(ct);
        _ = await command.ExecuteScalarAsync(ct);

        // Dentro de Where/Select el compilador emite árboles de expresión con ldtoken (subconsultas traducidas por EF Core),
        // nunca llamadas sincrónicas reales a Queryable.* ni Enumerable.ToList.
        var rows = await db.Set<SyncControlEntity>()
            .AsNoTracking()
            .Where(entity => entity.Active && db.Set<SyncControlEntity>().Any(other => other.Id == entity.Id))
            .Select(entity => new
            {
                entity.Id,
                RelatedCount = db.Set<SyncControlEntity>().Count(other => other.Id == entity.Id),
                FirstRelated = db.Set<SyncControlEntity>()
                    .Where(other => other.Id == entity.Id)
                    .Select(other => (Guid?)other.Id)
                    .FirstOrDefault(),
                RelatedIds = db.Set<SyncControlEntity>()
                    .Where(other => other.Id == entity.Id)
                    .Select(other => other.Id)
                    .ToList(),
            })
            .ToListAsync(ct);

        // LINQ en memoria sobre colecciones ya materializadas es válido.
        var inMemory = rows.Where(row => row.RelatedCount > 0).Select(row => row.Id).ToList();
        var array = inMemory.ToArray();
        return array.Length + inMemory.Count(id => id != Guid.Empty);
    }
}
