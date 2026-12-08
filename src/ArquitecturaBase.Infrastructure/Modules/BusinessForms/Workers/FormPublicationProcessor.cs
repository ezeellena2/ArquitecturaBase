using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

internal sealed partial class FormPublicationProcessor(
    IServiceScopeFactory scopes,
    ILogger<FormPublicationProcessor> logger)
    : IFormPublicationProcessor
{
    public async Task<bool> ProcessNextAsync(Guid? operationId, CancellationToken cancellationToken, bool channelSignaled = false)
    {
        FormPublicationWorkResponse? work = null;
        try
        {
            IReadOnlyList<Guid> operationIds;
            if (operationId is { } requestedId)
            {
                operationIds = [requestedId];
            }
            else
            {
                await using var candidates = scopes.CreateAsyncScope();
                operationIds = await candidates.ServiceProvider.GetRequiredService<IFormPublicationDispatchService>()
                    .ListDueOperationIdsAsync(cancellationToken);
            }

            foreach (var candidateId in operationIds)
            {
                await using var reservation = scopes.CreateAsyncScope();
                var result = await reservation.ServiceProvider.GetRequiredService<IFormPublicationDispatchService>()
                    .ReserveAsync(candidateId, cancellationToken, channelSignaled: channelSignaled && operationId == candidateId);
                if (result.IsFailure)
                {
                    return false;
                }

                if (result.Value is null)
                {
                    continue;
                }

                work = result.Value;
                break;
            }
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            LogCycleFailed(logger, exception.GetType().Name);
            return false;
        }

        if (work is null)
        {
            return false;
        }

        // F18: the dispatch and its result happen inside the trace of the request that accepted the publication.
        using var activity = FormsTelemetry.StartPublication(work.OperationId, work.TraceParent);
        try
        {
            IReadOnlyList<FormPublicationChannelProgress> progress;
            await using (var dispatch = scopes.CreateAsyncScope())
            {
                var dispatched = await dispatch.ServiceProvider.GetRequiredService<IFormPublicationChannelDispatchService>()
                    .DispatchAsync(work, cancellationToken);
                if (dispatched.IsFailure)
                {
                    return true;
                }

                progress = dispatched.Value.Progress;
            }

            await using var completion = scopes.CreateAsyncScope();
            await completion.ServiceProvider.GetRequiredService<IFormPublicationDispatchService>()
                .CompleteAsync(work, progress, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            // F18 & H10: the log names the operation and only the exception type; raw provider text never escapes.
            LogUnknown(logger, work.OperationId, exception.GetType().Name);
        }

        return true;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The outcome of form publication operation {OperationId} could not be confirmed after {ExceptionType}; durable recovery will inspect it.")]
    private static partial void LogUnknown(ILogger logger, Guid operationId, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "A round of form publications failed after {ExceptionType}; the next one tries again.")]
    private static partial void LogCycleFailed(ILogger logger, string exceptionType);
}
