using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;

public interface IExternalDatabaseRepository
{
    const string CodeConstraint = "IX_ExternalDatabaseConnections_Code";

    Task LockAsync(Guid id, CancellationToken cancellationToken);
    Task<ExternalDatabaseConnection?> GetAsync(Guid id, CancellationToken cancellationToken);
    void Add(ExternalDatabaseConnection connection);
    void Remove(ExternalDatabaseConnection connection);
}
