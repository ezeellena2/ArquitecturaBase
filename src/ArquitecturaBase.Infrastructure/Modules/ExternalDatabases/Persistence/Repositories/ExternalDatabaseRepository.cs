using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Persistence.Repositories;

internal sealed class ExternalDatabaseRepository(ApplicationDbContext database) : IExternalDatabaseRepository
{
    public Task<ExternalDatabaseConnection?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        database.Set<ExternalDatabaseConnection>().SingleOrDefaultAsync(connection => connection.Id == id, cancellationToken);

    public void Add(ExternalDatabaseConnection connection) => database.Set<ExternalDatabaseConnection>().Add(connection);

    public void Remove(ExternalDatabaseConnection connection) => database.Set<ExternalDatabaseConnection>().Remove(connection);

    public async Task LockAsync(Guid id, CancellationToken cancellationToken)
    {
        if (database.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("External database connection locking requires a transaction.");
        }

        await database.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM \"ExternalDatabaseConnections\" WHERE \"Id\" = {id} FOR UPDATE", cancellationToken);
    }
}
