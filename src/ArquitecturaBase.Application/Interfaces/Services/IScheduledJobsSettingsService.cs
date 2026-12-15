using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Services;

public interface IScheduledJobsSettingsService
{
    Task<Result<ScheduledJobsSettingsResponse>> GetAsync(CancellationToken cancellationToken);
    Task<Result<ScheduledJobSettingsResponse>> GetJobAsync(string jobId, CancellationToken cancellationToken);
    Task<Result> UpdateAsync(UpdateScheduledJobsRequest request, CancellationToken cancellationToken);
    Task<Result> RunAsync(string jobId, CancellationToken cancellationToken);
}
