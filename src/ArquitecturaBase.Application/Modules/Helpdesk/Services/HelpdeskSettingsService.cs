using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Configuración › Soporte (JT31, JT37, JT62, SO33 and SO63): reads the settings (defaults at revision 0 until the first save) and saves them
/// under their lock with the revision read, answering 409 if another save came first (ADR 0018).
/// </summary>
internal sealed class HelpdeskSettingsService(IHelpdeskSettingsReader reader, IHelpdeskSettingsRepository repository, IUnitOfWork unitOfWork,
    IRequestValidator validator, IHelpdeskSettingsCache cache, ILogger<HelpdeskSettingsService> logger) : IHelpdeskSettingsService
{
    public Task<Result<HelpdeskSettingsResponse>> GetAsync(CancellationToken cancellationToken) =>
        OperationLog.RunAsync<Result<HelpdeskSettingsResponse>>(logger, "ReadHelpdeskSettings", async () => await reader.FindAsync(cancellationToken));

    public Task<Result<HelpdeskSettingsResponse>> UpdateAsync(UpdateHelpdeskSettingsRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<HelpdeskSettingsResponse>>(logger, "UpdateHelpdeskSettings", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
            var result = await unitOfWork.ExecuteInTransactionAsync(async ct =>
            {
                await repository.LockAsync(ct);
                var stored = await repository.GetAsync(ct);
                var settings = stored ?? HelpdeskSettings.Create();
                var updated = settings.Update(request.ExpectedRevision!.Value, request.MaxVideoMiB!.Value, request.MaxRecordingMinutes!.Value,
                    request.ClosedRequestRetentionDays!.Value, request.ConfirmationDays!.Value);
                if (updated.IsFailure) return Result.Failure<HelpdeskSettingsResponse>(updated.Error);
                if (stored is null && settings.Revision > 0) repository.Add(settings);
                return Result.Success(HelpdeskSettingsResponse.From(settings));
            }, CommitPolicy.OnSuccess, cancellationToken);
            if (result.IsSuccess) await cache.InvalidateAsync();
            return result;
        });
    }
}
