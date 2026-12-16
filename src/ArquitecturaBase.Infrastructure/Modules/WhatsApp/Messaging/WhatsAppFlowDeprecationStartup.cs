using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Messaging;

/// <summary>
/// Al arrancar, si hay algún Flow publicado cuya versión el dueño confirma como no usada, publica un aviso para que RabbitMQ lo retire o
/// programe su vencimiento de sesión abierta (ADR 0039, MW4, H8).
/// </summary>
internal sealed partial class WhatsAppFlowDeprecationStartup(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IHostApplicationLifetime lifetime,
    ILogger<WhatsAppFlowDeprecationStartup> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await StartedAsync(stoppingToken))
        {
            return;
        }

        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var rows = await scope.ServiceProvider.GetRequiredService<IWhatsAppFlowReader>()
                .ListDeprecationScheduleAsync(timeProvider.GetUtcNow().UtcDateTime, stoppingToken);
            if (rows.Count == 0)
            {
                return;
            }

            var candidates = rows
                .Select(row => new StructuredFormVersionReference(row.DefinitionId, row.VersionId))
                .Distinct()
                .ToArray();
            var unused = await scope.ServiceProvider.GetRequiredService<IStructuredFormRetirementSource>()
                .ListUnusedAsync(candidates, stoppingToken);
            if (unused.Count > 0)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new WhatsAppFlowDeprecationsPending());
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            LogStartupFailed(logger, exception.GetType().Name);
        }
    }

    private async Task<bool> StartedAsync(CancellationToken stoppingToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var onStarted = lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await using var onStopping = stoppingToken.Register(() => started.TrySetCanceled(stoppingToken));
        try
        {
            await started.Task;
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "WhatsApp Flow retirement could not check for unused versions at startup ({ExceptionType}); they go on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
