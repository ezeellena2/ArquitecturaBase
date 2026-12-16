using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Messaging;

/// <summary>
/// Al arrancar, si quedaron propuestas con documentos por releer o extracciones de relectura por aplicar, publica un aviso para que RabbitMQ
/// las retome o programe su próxima vuelta (ADR 0039, MW4).
/// </summary>
internal sealed partial class FormDocumentRereadStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILogger<FormDocumentRereadStartup> logger)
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
            var reader = scope.ServiceProvider.GetRequiredService<IFormDocumentProposalReader>();
            var due = await reader.FindNextRereadAtAsync(timeProvider.GetUtcNow().UtcDateTime, stoppingToken);
            var rereading = due is null ? await reader.ListRereadingDocumentIdsAsync(1, stoppingToken) : [];
            if (due is not null || rereading.Count > 0)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new FormDocumentRereadsPending());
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
        Message = "Document rereading could not check for open work at startup ({ExceptionType}); it goes on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
