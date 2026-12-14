using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.ArchitectureTests;

// Casos de control para AsyncPersistenceAndStreamingTests (R6): cada tipo de nivel superior es una infracción deliberada o el
// patrón permitido. Nunca se ejecutan: sólo se lee su IL.

internal sealed class AsyncControlEntity
{
    public Guid Id { get; set; }

    public bool Active { get; set; }
}

internal sealed class SyncToDictionaryControl
{
    public static Dictionary<Guid, AsyncControlEntity> Run(DbContext db) =>
        db.Set<AsyncControlEntity>().Where(entity => entity.Active).ToDictionary(entity => entity.Id);
}

internal sealed class SyncToHashSetControl
{
    public static HashSet<Guid> Run(IQueryable<AsyncControlEntity> query) => query.Select(entity => entity.Id).ToHashSet();
}

internal sealed class SyncForeachControl
{
    public static int Run(DbContext db)
    {
        var count = 0;
        foreach (var entity in db.Set<AsyncControlEntity>().Where(entity => entity.Active))
        {
            count += entity.Active ? 1 : 0;
        }

        return count;
    }
}

internal sealed class SyncFindControl
{
    public static AsyncControlEntity? RunOnSet(DbContext db, Guid id) => db.Set<AsyncControlEntity>().Find(id);

    public static AsyncControlEntity? RunOnContext(DbContext db, Guid id) => db.Find<AsyncControlEntity>(id);
}

internal sealed class UploadCopiedToArrayControl
{
    public static async Task<byte[]> Run(IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }
}

internal sealed class AsyncEnumerationAllowedControl
{
    public static async Task<int> RunAsync(DbContext db, IFormFile file, Stream destination, CancellationToken cancellationToken)
    {
        var byId = await db.Set<AsyncControlEntity>().Where(entity => entity.Active).ToDictionaryAsync(entity => entity.Id, cancellationToken);
        var ids = await db.Set<AsyncControlEntity>().Select(entity => entity.Id).ToHashSetAsync(cancellationToken);
        var found = await db.Set<AsyncControlEntity>().FindAsync([Guid.Empty], cancellationToken);
        await foreach (var entity in db.Set<AsyncControlEntity>().AsAsyncEnumerable().WithCancellation(cancellationToken))
        {
            ids.Add(entity.Id);
        }

        // Lo que ya está en memoria se recorre y se busca sin ir a la base.
        var loaded = await db.Set<AsyncControlEntity>().ToListAsync(cancellationToken);
        var inMemory = loaded.ToDictionary(entity => entity.Id).Keys.ToHashSet();
        foreach (var entity in loaded)
        {
            inMemory.Add(entity.Id);
        }

        var first = loaded.Find(entity => entity.Active);

        // Una subida va por stream, sin copiarla entera a un arreglo.
        await file.CopyToAsync(destination, cancellationToken);
        return byId.Count + ids.Count + inMemory.Count + (found is null ? 0 : 1) + (first is null ? 0 : 1);
    }
}
