using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Infrastructure.Jobs;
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
    IServiceScopeFactory scopeFactory,
    FormCatalogFeedProcessor processor,
    ILogger<FormCatalogFeedJob> logger)
    : ConfigurableHangfireJob<FormCatalogFeedJob>(scopeFactory), IRecurringJobDemand
{
    public const string Id = "form-catalog-feeds";

    public override string JobId => Id;

    public override string CronExpression => "*/5 * * * *";

    public async Task<DateTime?> FindNextUtcAsync(DateTime nowUtc, CancellationToken cancellationToken)
    {
        await using var scope = ScopeFactory.CreateAsyncScope();
        var feeds = scope.ServiceProvider.GetServices<IStructuredCatalogFeed>().ToArray();
        var keys = feeds.SelectMany(feed => feed.Catalogs).Select(catalog => catalog.Key).ToArray();
        if (keys.Length == 0) return null;
        var rows = await scope.ServiceProvider.GetRequiredService<IFormCatalogFeedReader>().ListAsync(keys, cancellationToken);
        var stored = rows.Select(row => row.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var feed in feeds)
        {
            if (feed.Catalogs.Any(catalog => !stored.Contains(catalog.Key)) && await feed.IsReadyAsync(cancellationToken))
                return nowUtc;
        }
        return rows.Min(row => (DateTime?)row.NextCheckUtc(nowUtc));
    }

    protected override Task ExecuteAsync(CancellationToken cancellationToken) => processor.ProcessDueAsync(cancellationToken);

    protected override void OnFailure(string exceptionType) => LogCycleFailed(logger, exceptionType);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The round of fed catalogs failed after {ExceptionType}; the next one tries again.")]
    private static partial void LogCycleFailed(ILogger logger, string exceptionType);
}
