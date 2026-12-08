using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

// The inbox's retention (task 7, F40, MW6): each hour in Hangfire, in a scope of its own, the documents whose deletion date passed go,
// batches one after another (IFormReceivedDocumentRetentionService); a failure logs only the exception type and sanitizes the error.
internal sealed partial class FormReceivedDocumentRetentionJob(
    IServiceScopeFactory scopeFactory,
    ILogger<FormReceivedDocumentRetentionJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "form-received-document-retention";

    public string JobId => Id;

    public string CronExpression => "20 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<FormReceivedDocumentRetentionJob>(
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
                await scope.ServiceProvider.GetRequiredService<IFormReceivedDocumentRetentionService>().PurgeExpiredAsync(ct);
            },
            exceptionType => RetentionFailed(logger, exceptionType),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Received documents retention failed after {ExceptionType}.")]
    private static partial void RetentionFailed(ILogger logger, string exceptionType);
}
