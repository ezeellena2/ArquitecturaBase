using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;

public interface IExternalDatabaseTester
{
    Task<Result> TestAsync(ExternalDatabaseTestRow connection, CancellationToken cancellationToken);
}
