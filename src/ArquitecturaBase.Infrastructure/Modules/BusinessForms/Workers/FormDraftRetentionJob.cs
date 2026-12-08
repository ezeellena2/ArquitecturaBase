using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

internal sealed partial class FormDraftRetentionJob(
    IServiceScopeFactory scopeFactory,
    ILogger<FormDraftRetentionJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "form-draft-retention";

    public string JobId => Id;

    public string CronExpression => "*/15 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<FormDraftRetentionJob>(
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
                await scope.ServiceProvider.GetRequiredService<IFormDraftRetentionService>().PurgeExpiredResultsAsync(ct);
            },
            exceptionType => RetentionFailed(logger, exceptionType),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Error, Message = "Form draft result retention failed after {ExceptionType}.")]
    private static partial void RetentionFailed(ILogger logger, string exceptionType);
}
