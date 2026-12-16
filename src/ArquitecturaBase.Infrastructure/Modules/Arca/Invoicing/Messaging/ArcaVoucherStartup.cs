using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Invoicing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ArquitecturaBase.Infrastructure.Messaging;

namespace ArquitecturaBase.Infrastructure.Modules.Arca.Invoicing.Messaging;

/// <summary>
/// Al arrancar, si quedó algún comprobante ARCA o PDF fiscal pendiente, publica un aviso para que el consumidor lo retome o programe su
/// próximo intento (ADR 0039, MW5).
/// </summary>
internal sealed partial class ArcaVoucherStartup(
    IServiceScopeFactory scopes,
    IHostApplicationLifetime lifetime,
    TimeProvider timeProvider,
    ILogger<ArcaVoucherStartup> logger) : BackgroundService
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
            var due = await scope.ServiceProvider.GetRequiredService<IArcaVoucherReader>()
                .FindNextDueAtAsync(timeProvider.GetUtcNow().UtcDateTime, stoppingToken);
            if (due is not null)
            {
                await scope.ServiceProvider.GetRequiredService<StartupSignal>().PublishAsync(new ArcaVouchersPending());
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
        Message = "ARCA voucher queue could not check for pending work at startup ({ExceptionType}); it goes on with the next notice.")]
    private static partial void LogStartupFailed(ILogger logger, string exceptionType);
}
