using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

internal sealed partial class FormActionProcessor(
    IServiceScopeFactory scopes,
    ILogger<FormActionProcessor> logger)
    : IFormActionProcessor
{
    public async Task<bool> ProcessNextAsync(Guid? runId, CancellationToken cancellationToken)
    {
        IReadOnlyList<Guid> ids;
        if (runId is { } id)
        {
            ids = [id];
        }
        else
        {
            await using var scope = scopes.CreateAsyncScope();
            ids = await scope.ServiceProvider.GetRequiredService<IFormActionDispatchService>().ListDueIdsAsync(cancellationToken);
        }

        var progressed = false;
        foreach (var candidate in ids)
        {
            try
            {
                FormActionWorkResponse? work;
                await using (var reservation = scopes.CreateAsyncScope())
                {
                    var result = await reservation.ServiceProvider.GetRequiredService<IFormActionDispatchService>()
                        .ReserveAsync(candidate, cancellationToken);
                    // F2: a run that cannot go on (failed, or waiting for a person) is told once to whoever loaded the response.
                    if (result.IsSuccess && result.Value is null && reservation.ServiceProvider.GetService<IFormActionStallService>() is { } stalls)
                    {
                        await stalls.NotifyAsync(candidate, cancellationToken);
                    }

                    if (result.IsFailure || result.Value is null)
                    {
                        continue;
                    }

                    work = result.Value;
                    progressed = true;
                }

                // F18: the run's effect and its result happen inside the trace where the run was created.
                using var activity = FormsTelemetry.StartAction(work.RunId, work.Kind, work.TraceParent);
                FormActionOutcomeResponse outcome;
                await using (var effect = scopes.CreateAsyncScope())
                {
                    outcome = await effect.ServiceProvider.GetRequiredService<IFormActionEffectService>()
                        .ExecuteAsync(work, cancellationToken);
                }

                await using (var completion = scopes.CreateAsyncScope())
                {
                    await completion.ServiceProvider.GetRequiredService<IFormActionDispatchService>()
                        .CompleteAsync(work, outcome, cancellationToken);
                }

                if (outcome.State is FormActionRunState.Failed or FormActionRunState.Uncertain)
                {
                    await using var stallScope = scopes.CreateAsyncScope();
                    if (stallScope.ServiceProvider.GetService<IFormActionStallService>() is { } stalls)
                    {
                        await stalls.NotifyAsync(candidate, cancellationToken);
                    }
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                LogUnknown(logger, candidate, exception.GetType().Name);
            }
        }

        return progressed;
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "The outcome of form action run {RunId} could not be confirmed after {ExceptionType}; durable recovery will inspect it.")]
    private static partial void LogUnknown(ILogger logger, Guid runId, string exceptionType);
}
