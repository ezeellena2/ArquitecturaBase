using ArquitecturaBase.Application.Models.Reports;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Services;

/// <summary>Any report of the installation, by its key (ADR 0055). Each one asks for its own permission.</summary>
public interface IReportService
{
    /// <summary>The ones the account can see, in alphabetical order.</summary>
    Task<Result<IReadOnlyList<ReportListItemResponse>>> ListAsync(CancellationToken cancellationToken);

    Task<Result<ReportResponse>> GetAsync(string key, CancellationToken cancellationToken);

    Task<Result<ReportSearchResponse>> SearchAsync(string key, SearchReportRequest request, CancellationToken cancellationToken);

    /// <summary>A record of that list with all its data and what it has inside.</summary>
    Task<Result<ReportRecordResponse>> OpenAsync(string key, OpenReportRecordRequest request, CancellationToken cancellationToken);
}
