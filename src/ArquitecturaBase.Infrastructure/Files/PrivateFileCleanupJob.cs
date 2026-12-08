using ArquitecturaBase.Application.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Files;

/// <summary>MW6 (ADR 0039): limpieza horaria de archivos privados huérfanos o vencidos en Hangfire.</summary>
internal sealed partial class PrivateFileCleanupJob(
    IServiceScopeFactory scopeFactory,
    ILogger<PrivateFileCleanupJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "private-file-cleanup";

    public string JobId => Id;

    public string CronExpression => "15 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<PrivateFileCleanupJob>(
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
                await scope.ServiceProvider.GetRequiredService<IPrivateFileCleanupService>().PurgeAsync(ct);
            },
            exceptionType => CleanupFailed(logger, exceptionType),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Private file cleanup failed with {ExceptionType}.")]
    private static partial void CleanupFailed(ILogger logger, string exceptionType);
}
