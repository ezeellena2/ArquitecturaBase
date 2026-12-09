using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;

public interface IArcaPointsOfSaleCache
{
    Task<ArcaServiceReply<IReadOnlyList<ArcaPointOfSale>>> ReadAsync(ArcaServiceSession session, CancellationToken cancellationToken);
}
