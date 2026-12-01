using ArquitecturaBase.Application.Modules.Helpdesk.Models;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;

/// <summary>Lecturas sin seguimiento de los pedidos; van siempre a la base, así ven lo que confirmó el worker.</summary>
public interface IHelpdeskRequestReader
{
    Task<HelpdeskRequestResponse?> FindAsync(Guid requestId, CancellationToken cancellationToken);
}
