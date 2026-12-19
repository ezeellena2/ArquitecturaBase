using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Services;

public interface IExternalDatabaseVerificationService
{
    Task<Result<ExternalDatabaseConnectionResponse>> TestAsync(Guid id, CancellationToken cancellationToken, long? expectedRevision = null);
}

public interface IExternalDatabaseService : IExternalDatabaseVerificationService
{
    Task<Result<PagedResult<ExternalDatabaseConnectionResponse>>> ListAsync(ListExternalDatabasesRequest request, CancellationToken cancellationToken);
    Task<Result<ExternalDatabaseConnectionResponse>> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<Result<ExternalDatabaseConnectionResponse>> SaveAsync(SaveExternalDatabaseRequest request, CancellationToken cancellationToken);
    /// <summary>Reads an uploaded certificate file, base64, so the dialog shows it before saving. Nothing is stored.</summary>
    Result<ExternalDatabaseServerCertificateResponse> InspectServerCertificate(string content);
    Task<Result> DeleteAsync(Guid id, long expectedRevision, CancellationToken cancellationToken);
}
