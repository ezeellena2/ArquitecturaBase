using ArquitecturaBase.Application.Interfaces.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// ADR 0039 (MW6, H12): purga <c>QueuedDeliveries</c> vencidos por reloj cuando no entran reservas de envío.
/// </summary>
internal sealed partial class QueuedDeliveriesRetentionJob(
    IServiceScopeFactory scopeFactory,
    ILogger<QueuedDeliveriesRetentionJob> logger)
    : ConfigurableHangfireJob<QueuedDeliveriesRetentionJob>(scopeFactory)
{
    public const string Id = "queued-deliveries-retention";

    public override string JobId => Id;

    public override string CronExpression => "0 * * * *";

    protected override async Task ExecuteAsync(CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>().PurgeExpiredAsync(cancellationToken);
    }

    protected override void OnFailure(string exceptionType) => LogFailed(logger, exceptionType);

    [LoggerMessage(Level = LogLevel.Error, Message = "Queued deliveries retention failed with {ExceptionType}.")]
    private static partial void LogFailed(ILogger logger, string exceptionType);
}
