using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Borra en lotes los pedidos cerrados cuyo <c>ClosedAtUtc</c> superó <c>ClosedRequestRetentionDays</c> (JT37), sin llamar a
/// Jira y respetando los problemas resueltos que todavía esperan «¿Se arregló?» (JT62, con los días de «Esperar la confirmación» y
/// sin <c>ConfirmedAtUtc</c> desde la resolución) y los reabiertos. Cada lote abre un
/// único límite bajo el lock <c>helpdesk:retention</c> sin esperar, así dos copias nunca corren a la vez; los logs llevan
/// sólo cantidades.
/// </summary>
internal sealed partial class HelpdeskClosedRequestRetentionService(
    IHelpdeskRequestRepository repository,
    IHelpdeskSettingsReader settings,
    IUnitOfWork unitOfWork,
    TimeProvider timeProvider,
    ILogger<HelpdeskClosedRequestRetentionService> logger) : IHelpdeskClosedRequestRetentionService
{
    public const int BatchSize = 100;

    public async Task<Result<bool>> PurgeBatchAsync(CancellationToken cancellationToken)
    {
        var currentSettings = await settings.FindAsync(cancellationToken);
        var deleted = 0;

        var result = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            if (await repository.ExistsOtherRetentionRunAsync(ct))
            {
                LogOtherRun(logger);
                return Result.Success(false);
            }

            var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
            var retentionCutoffUtc = nowUtc.AddDays(-currentSettings.ClosedRequestRetentionDays);
            var confirmationCutoffUtc = nowUtc.AddDays(-currentSettings.ConfirmationDays);

            var expired = await repository.ListExpiredClosedAsync(retentionCutoffUtc, confirmationCutoffUtc, BatchSize, ct);
            if (expired.Count == 0) return Result.Success(false);

            await repository.RemoveRangeAsync(expired, ct);
            deleted = expired.Count;
            return Result.Success(deleted >= BatchSize);
        }, CommitPolicy.OnSuccess, cancellationToken);

        if (result.IsSuccess && deleted > 0) LogPurged(logger, deleted);
        return result;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Helpdesk closed request retention removed {DeletedRequests} requests")]
    private static partial void LogPurged(ILogger logger, int deletedRequests);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Another instance is already running helpdesk closed request retention")]
    private static partial void LogOtherRun(ILogger logger);
}
