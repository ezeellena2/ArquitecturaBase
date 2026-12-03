using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk;

/// <summary>
/// La pasada diaria que borra de la app los pedidos cerrados vencidos (JT37): corre al arrancar y después una vez por día,
/// lote por lote en su propio scope (<see cref="IHelpdeskClosedRequestRetentionService"/>), sin llamar a Jira. Se registra
/// sólo con el módulo prendido y en los tests no corre sola (<see cref="HelpdeskDispatchWorkerOptions.ProcessInBackground"/>).
/// </summary>
internal sealed partial class HelpdeskClosedRequestRetentionBackgroundService(
    IServiceScopeFactory scopes,
    IOptions<HelpdeskDispatchWorkerOptions> options,
    TimeProvider timeProvider,
    ILogger<HelpdeskClosedRequestRetentionBackgroundService> logger) : BackgroundService
{
    public static readonly TimeSpan RunInterval = TimeSpan.FromDays(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.ProcessInBackground) return;

        using var timer = new PeriodicTimer(RunInterval, timeProvider);
        try
        {
            do
            {
                try
                {
                    await RunAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    LogRunFailed(logger, exception.GetType().Name);
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
    }

    /// <summary>Una pasada entera por lotes. La usan el ciclo diario y las pruebas de integración.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        while (await PurgeBatchInScopeAsync(cancellationToken) is { IsSuccess: true, Value: true })
        {
        }
    }

    private async Task<Result<bool>> PurgeBatchInScopeAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IHelpdeskClosedRequestRetentionService>().PurgeBatchAsync(cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Helpdesk closed request retention failed with {ExceptionType}; it runs again in the next round")]
    private static partial void LogRunFailed(ILogger logger, string exceptionType);
}
