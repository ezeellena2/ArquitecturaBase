using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Persistence;

public interface IExternalDatabaseReader
{
    Task<PagedResult<ExternalDatabaseConnectionResponse>> ListAsync(ListExternalDatabasesRequest request, CancellationToken cancellationToken);
    Task<ExternalDatabaseConnectionResponse?> FindAsync(Guid id, CancellationToken cancellationToken);
    Task<ExternalDatabaseConnectionResponse?> FindByCodeAsync(string code, CancellationToken cancellationToken);
    Task<ExternalDatabaseTestRow?> FindTestRowAsync(Guid id, CancellationToken cancellationToken);
}
