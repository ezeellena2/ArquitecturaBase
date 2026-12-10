using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface IExternalDatabaseTargetPolicy
{
    (int Start, int End) TunnelPortRange { get; }
    Task<Result> ValidateAsync(ExternalDatabaseTarget target, CancellationToken cancellationToken);
}
