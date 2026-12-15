using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Workers;

/// <summary>
/// MW6 (ADR 0039): mantenimiento horario del asistente en Hangfire: concilia de respaldo lo vencido que nadie cerró, purga el
/// contenido vencido por lotes y mide la carga.
/// </summary>
internal sealed partial class AiAssistantRetentionJob(
    IServiceScopeFactory scopes,
    TimeProvider timeProvider,
    IOptions<AiAssistantOptions> options,
    AiAssistantTelemetry telemetry,
    ILogger<AiAssistantRetentionJob> logger)
    : ConfigurableHangfireJob<AiAssistantRetentionJob>(scopes)
{
    public const string Id = "ai-assistant-retention";

    public override string JobId => Id;

    public override string CronExpression => "10 * * * *";

    protected override Task ExecuteAsync(CancellationToken cancellationToken) => RunCoreAsync(cancellationToken);

    protected override void OnFailure(string exceptionType)
    {
        telemetry.RecordMaintenanceFailure();
        LogMaintenanceFailed(logger, exceptionType);
    }

    private async Task RunCoreAsync(CancellationToken cancellationToken)
    {
        await using (var scope = ScopeFactory.CreateAsyncScope())
        {
            var reconciled = await scope.ServiceProvider.GetRequiredService<IAiAssistantRetentionService>().ReconcileExpiredBatchAsync(cancellationToken);
            if (reconciled.IsFailure)
            {
                telemetry.RecordMaintenanceFailure();
                LogMaintenanceRejected(logger, "reconcile", reconciled.Error.Code);
            }
        }

        await PurgeDueContentAsync(cancellationToken);

        await using (var scope = ScopeFactory.CreateAsyncScope())
        {
            telemetry.Observe(await scope.ServiceProvider.GetRequiredService<IAiAssistantReader>()
                .FindWorkloadAsync(timeProvider.GetUtcNow().UtcDateTime, options.Value.Limits.LeaseGraceSeconds, cancellationToken));
        }
    }

    private async Task PurgeDueContentAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            await using var scope = ScopeFactory.CreateAsyncScope();
            var purged = await scope.ServiceProvider.GetRequiredService<IAiAssistantRetentionService>().PurgeBatchAsync(cancellationToken);
            if (purged.IsFailure)
            {
                telemetry.RecordMaintenanceFailure();
                LogMaintenanceRejected(logger, "purge", purged.Error.Code);
                return;
            }

            if (purged.Value < options.Value.Limits.MaintenanceBatchSize)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistant maintenance failed with {ExceptionType}; durable content remains scheduled for another pass.")]
    private static partial void LogMaintenanceFailed(ILogger logger, string exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Assistant maintenance unit {Unit} was rejected with {Code}.")]
    private static partial void LogMaintenanceRejected(ILogger logger, string unit, string code);
}
