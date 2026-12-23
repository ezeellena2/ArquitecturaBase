using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Services;

/// <summary>Any report of the installation, by its key (ADR 0055). Each one asks for its own permission.</summary>
public interface IReportService
{
    Task<Result<ReportResponse>> GetAsync(string key, CancellationToken cancellationToken);

    Task<Result<ReportSearchResponse>> SearchAsync(string key, SearchReportRequest request, CancellationToken cancellationToken);
}
