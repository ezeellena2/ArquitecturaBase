using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using ArquitecturaBase.Infrastructure.Persistence.Extensions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Repositories;

internal sealed class HelpdeskSyncRepository(ApplicationDbContext dbContext) : IHelpdeskSyncRepository
{
    /// <summary>
    /// <c>FOR UPDATE</c> sobre la única fila, que siembra la migración: quien llega mientras otra consulta la tiene espera lo
    /// que dura su límite (unos milisegundos, sin HTTP adentro) y después ve lo que guardó.
    /// </summary>
    public async Task<HelpdeskSync> GetLockedAsync(CancellationToken cancellationToken)
    {
        dbContext.RequireTransaction();

        // A round can use several transactions in one scope; the lock must read a fresh snapshot of the singleton.
        var tracked = dbContext.Set<HelpdeskSync>().Local.SingleOrDefault();
        if (tracked is not null) dbContext.Entry(tracked).State = EntityState.Detached;

        // Sin componer la consulta: el lock tiene que ir en la consulta que se manda tal cual.
        var locked = await dbContext.Set<HelpdeskSync>()
            .FromSql($"""SELECT * FROM "HelpdeskSyncs" WHERE "Id" = {HelpdeskSync.SingletonId} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return locked.SingleOrDefault() ?? throw new InvalidOperationException("The migration seeds the helpdesk sync row.");
    }
}
