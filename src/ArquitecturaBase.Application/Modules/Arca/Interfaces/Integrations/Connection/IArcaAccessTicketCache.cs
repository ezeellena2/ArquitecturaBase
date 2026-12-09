using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Domain.Modules.Arca.Connection;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Connection;

public interface IArcaAccessTicketCache
{
    Task<ArcaTicketRow?> FindAsync(Guid certificateId, ArcaServiceCode service, CancellationToken cancellationToken);

    /// <summary>Descarta el ticket después del commit, con un plazo propio independiente del pedido.</summary>
    Task InvalidateAsync(Guid certificateId, ArcaServiceCode service);
}
