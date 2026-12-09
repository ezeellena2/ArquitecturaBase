using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Models.Registry;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Registry;

/// <summary>The live registry lookup used when a cached response cannot be served.</summary>
public interface IArcaRegistryLookup
{
    Task<Result<ArcaServiceReply<ArcaRegistryPerson>>> FindAsync(Guid connectionId, string cuit, bool isBackground, CancellationToken cancellationToken);
}
