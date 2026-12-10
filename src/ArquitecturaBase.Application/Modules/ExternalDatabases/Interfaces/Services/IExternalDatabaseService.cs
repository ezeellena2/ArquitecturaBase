using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;

public interface IExternalDatabaseService
{
    Task<Result<PagedResult<ExternalDatabaseConnectionResponse>>> ListAsync(ListExternalDatabasesRequest request, CancellationToken cancellationToken);
    Task<Result<ExternalDatabaseConnectionResponse>> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<ExternalDatabaseConnectionResponse>> SaveAsync(SaveExternalDatabaseRequest request, CancellationToken cancellationToken);
    Task<Result<ExternalDatabaseConnectionResponse>> TestAsync(Guid id, CancellationToken cancellationToken);
    Task<Result> DeleteAsync(Guid id, CancellationToken cancellationToken);
}
