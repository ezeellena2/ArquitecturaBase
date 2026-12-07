using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;

/// <summary>
/// El mantenimiento del asistente, una vez cada <see cref="AiAssistantOptions.MaintenanceIntervalMinutes"/> (60 min, H12) hasta que
/// MW6 lo pase a un job de Hangfire: purga el contenido vencido, mide la carga y concilia por lotes lo vencido que nadie cerró. El
/// cierre de cada turno a su hora lo programa su alta (ADR 0039); este lote es el respaldo, sin aviso al canal.
/// </summary>
internal sealed partial class AiAssistantRetentionBackgroundService(
    IServiceScopeFactory scopes, TimeProvider timeProvider, IOptions<AiAssistantOptions> options,
    AiAssistantTelemetry telemetry, ILogger<AiAssistantRetentionBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.ProcessInBackground) return;
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var reconciled = await scope.ServiceProvider.GetRequiredService<IAiAssistantRetentionService>().ReconcileExpiredBatchAsync(stoppingToken);
                    if (reconciled.IsFailure)
                    {
                        telemetry.RecordMaintenanceFailure();
                        LogMaintenanceRejected(logger, "reconcile", reconciled.Error.Code);
                    }
                }
                await PurgeDueContentAsync(stoppingToken);
                await using (var scope = scopes.CreateAsyncScope())
                {
                    telemetry.Observe(await scope.ServiceProvider.GetRequiredService<IAiAssistantReader>()
                        .FindWorkloadAsync(timeProvider.GetUtcNow().UtcDateTime, options.Value.Limits.LeaseGraceSeconds, stoppingToken));
                }
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                telemetry.RecordMaintenanceFailure();
                LogMaintenanceFailed(logger, exception.GetType().Name);
            }
            try { await Task.Delay(TimeSpan.FromMinutes(options.Value.MaintenanceIntervalMinutes), timeProvider, stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
        }
    }

    private async Task PurgeDueContentAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var scope = scopes.CreateAsyncScope();
            var purged = await scope.ServiceProvider.GetRequiredService<IAiAssistantRetentionService>().PurgeBatchAsync(cancellationToken);
            if (purged.IsFailure)
            {
                telemetry.RecordMaintenanceFailure();
                LogMaintenanceRejected(logger, "purge", purged.Error.Code);
                return;
            }
            if (purged.Value < options.Value.Limits.MaintenanceBatchSize) return;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistant maintenance failed with {ExceptionType}; durable content remains scheduled for another pass.")]
    private static partial void LogMaintenanceFailed(ILogger logger, string exceptionType);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistant maintenance unit {Unit} was rejected with {Code}.")]
    private static partial void LogMaintenanceRejected(ILogger logger, string unit, string code);
}
