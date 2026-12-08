using ArquitecturaBase.Application.Interfaces.Services;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Jobs;

/// <summary>
/// ADR 0039 (MW6, H12): purga <c>QueuedDeliveries</c> vencidos por reloj cuando no entran reservas de envío.
/// </summary>
internal sealed partial class QueuedDeliveriesRetentionJob(
    IServiceScopeFactory scopeFactory,
    ILogger<QueuedDeliveriesRetentionJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "queued-deliveries-retention";

    public string JobId => Id;

    public string CronExpression => "0 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<QueuedDeliveriesRetentionJob>(
            JobId,
            job => job.RunAsync(CancellationToken.None),
            CronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public Task RunAsync(CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(
            JobId,
            async ct =>
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                await scope.ServiceProvider.GetRequiredService<IDeliveryQueueService>().PurgeExpiredAsync(ct);
            },
            exceptionType => LogFailed(logger, exceptionType),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Queued deliveries retention failed with {ExceptionType}.")]
    private static partial void LogFailed(ILogger logger, string exceptionType);
}
