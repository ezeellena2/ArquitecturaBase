using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ArquitecturaBase.Infrastructure.Persistence.WorkNotices;

/// <summary>
/// Avisa a los workers en la misma transacción que guarda su trabajo (ADR 0038). Antes de guardar junta los trabajos que
/// declaran las filas agregadas o modificadas (<see cref="WorkNotice"/>) y, si el guardado salió bien, emite un
/// <c>pg_notify</c> por cada uno. Dentro de la transacción del caso de uso, PostgreSQL los entrega sólo si confirma, y los
/// repetidos llegan una vez. Se registra después del borrado lógico y la auditoría, así mira lo que dejaron. Es scoped, como
/// el contexto.
/// </summary>
internal sealed class WorkNoticeInterceptor : SaveChangesInterceptor
{
    private const string NotifySql = "SELECT pg_notify({0}, work) FROM unnest({1}) AS work";

    private readonly HashSet<string> _works = new(StringComparer.Ordinal);

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);

        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);

        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (TakeWorks() is { Length: > 0 } works && eventData.Context is { } context)
        {
            context.Database.ExecuteSqlRaw(NotifySql, WorkNotice.Channel, works);
        }

        return base.SavedChanges(eventData, result);
    }

    public override async ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        if (TakeWorks() is { Length: > 0 } works && eventData.Context is { } context)
        {
            // Sin el token del pedido: lo guardado ya está guardado, y su aviso tiene que salir.
            await context.Database.ExecuteSqlRawAsync(NotifySql, [WorkNotice.Channel, works], CancellationToken.None);
        }

        return await base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        _works.Clear();
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        _works.Clear();
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    public override void SaveChangesCanceled(DbContextEventData eventData)
    {
        _works.Clear();
        base.SaveChangesCanceled(eventData);
    }

    public override Task SaveChangesCanceledAsync(DbContextEventData eventData, CancellationToken cancellationToken = default)
    {
        _works.Clear();
        return base.SaveChangesCanceledAsync(eventData, cancellationToken);
    }

    private void Collect(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            foreach (var work in WorkNotice.WorksOf(entry))
            {
                _works.Add(work);
            }
        }
    }

    private string[] TakeWorks()
    {
        string[] works = [.. _works];
        _works.Clear();
        return works;
    }
}
