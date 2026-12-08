using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
using Hangfire;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Workers;

/// <summary>
/// Refreshes the External catalogs that are due, each in its own scope: one that fails does not stop the others, and its
/// failure stays recorded on the catalog. Scheduled every 5 minutes in Hangfire (MW6) and exits with a lightweight EXISTS check
/// when none are due (H14).
/// </summary>
internal sealed partial class FormCatalogFeedProcessor(
    IServiceScopeFactory scopes,
    ILogger<FormCatalogFeedProcessor> logger)
{
    public async Task ProcessDueAsync(CancellationToken cancellationToken)
    {
        IReadOnlyList<string> keys;
        await using (var scope = scopes.CreateAsyncScope())
        {
            keys = await scope.ServiceProvider.GetRequiredService<IFormCatalogFeedService>().ListDueAsync(cancellationToken);
        }

        foreach (var key in keys)
        {
            try
            {
                await using (var reservation = scopes.CreateAsyncScope())
                {
                    var reserved = await reservation.ServiceProvider.GetRequiredService<IFormCatalogFeedService>().ReserveAsync(key, cancellationToken);
                    if (reserved.IsFailure || !reserved.Value) continue;
                }

                Application.Models.StructuredData.StructuredFeedReadResponse read;
                await using (var reading = scopes.CreateAsyncScope())
                {
                    read = await reading.ServiceProvider.GetRequiredService<IFormCatalogFeedService>().ReadAsync(key, cancellationToken);
                }

                await using var applying = scopes.CreateAsyncScope();
                await applying.ServiceProvider.GetRequiredService<IFormCatalogFeedService>().ApplyAsync(key, read, cancellationToken);
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                LogFailed(logger, key, exception.GetType().Name);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The fed catalog {CatalogKey} could not be refreshed after {ExceptionType}; it is tried again later.")]
    private static partial void LogFailed(ILogger logger, string catalogKey, string exceptionType);
}

internal sealed partial class FormCatalogFeedJob(
    FormCatalogFeedProcessor processor,
    ILogger<FormCatalogFeedJob> logger)
    : IHangfireRecurringJob
{
    public const string Id = "form-catalog-feeds";

    public string JobId => Id;

    public string CronExpression => "*/5 * * * *";

    public void Register(IRecurringJobManager manager) =>
        manager.AddOrUpdate<FormCatalogFeedJob>(
            JobId,
            job => job.RunAsync(CancellationToken.None),
            CronExpression,
            new RecurringJobOptions { TimeZone = TimeZoneInfo.Utc });

    public Task RunAsync(CancellationToken cancellationToken) =>
        HangfireJobRunner.RunAsync(
            JobId,
            processor.ProcessDueAsync,
            exceptionType => LogCycleFailed(logger, exceptionType),
            cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The round of fed catalogs failed after {ExceptionType}; the next one tries again.")]
    private static partial void LogCycleFailed(ILogger logger, string exceptionType);
}
