using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;

/// <summary>Las opciones de la clasificación guardadas con el pedido, sin seguimiento: lo único que lee la capacidad que lo clasifica.</summary>
internal sealed class HelpdeskClassificationReader(ApplicationDbContext dbContext) : IHelpdeskClassificationReader
{
    public Task<HelpdeskClassificationOptions?> FindOptionsAsync(Guid requestId, CancellationToken cancellationToken) =>
        dbContext.Set<HelpdeskRequest>().AsNoTracking()
            .Where(request => request.Id == requestId)
            .Select(request => request.ClassificationOptions)
            .SingleOrDefaultAsync(cancellationToken);
}
