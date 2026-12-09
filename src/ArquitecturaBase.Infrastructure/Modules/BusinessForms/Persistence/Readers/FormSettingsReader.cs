using System.Diagnostics;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.BusinessForms.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArquitecturaBase.Infrastructure.Modules.BusinessForms.Persistence.Readers;

// Configuración › Formularios is cached for five minutes and invalidated after saving, with direct PostgreSQL reads inside transactions or if Redis is down.
internal sealed partial class FormSettingsReader(
    ApplicationDbContext dbContext,
    RedisCache? cache = null,
    ILogger<FormSettingsReader>? logger = null) : IFormSettingsReader
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private static long lastWarning;

    public async Task<FormSettingsResponse> FindAsync(CancellationToken cancellationToken)
    {
        if (cache is null || dbContext.Database.CurrentTransaction is not null)
        {
            return await FormSettingsQuery.FindAsync(dbContext, cancellationToken);
        }

        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, FormSettingsResponse>(
                FormSettingsCache.CacheKey,
                0,
                static (db, _, token) => FormSettingsQuery.FindAsync(db, token),
                Expiration,
                cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            LogReadFromDatabase(exception);
            return await FormSettingsQuery.FindAsync(dbContext, cancellationToken);
        }
    }

    private void LogReadFromDatabase(Exception exception)
    {
        var activeLogger = logger ?? NullLogger<FormSettingsReader>.Instance;
        if (TryOpenWarningWindow(ref lastWarning, Stopwatch.GetTimestamp(), WarningWindow))
        {
            ReadFromDatabase(activeLogger, exception);
        }
        else
        {
            ReadFromDatabaseAgain(activeLogger);
        }
    }

    private static bool TryOpenWarningWindow(ref long last, long now, TimeSpan window)
    {
        var previous = Interlocked.Read(ref last);
        return (previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= window)
            && Interlocked.CompareExchange(ref last, now, previous) == previous;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond: the BusinessForms settings were read from the database.")]
    private static partial void ReadFromDatabase(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Redis did not respond again: the BusinessForms settings were read from the database; the Warning comes once a minute.")]
    private static partial void ReadFromDatabaseAgain(ILogger logger);
}

/// <summary>The saved row of Configuración › Formularios, or today's values at revision 0; the readers that need a value inside their own query read it here.</summary>
internal static class FormSettingsQuery
{
    public static async Task<FormSettingsResponse> FindAsync(ApplicationDbContext dbContext, CancellationToken cancellationToken) =>
        await dbContext.Set<BusinessFormsSettings>().AsNoTracking().Where(settings => settings.Id == BusinessFormsSettings.SingletonId)
            .Select(settings => new FormSettingsResponse(settings.MaxFileSizeMiB, settings.DailyRereadsPerAsker, settings.SimilarDocumentsToSuggest,
                settings.ProposedExpiryDays, settings.DiscardedRetentionDays, settings.Revision))
            .SingleOrDefaultAsync(cancellationToken) ?? FormSettingsResponse.From(BusinessFormsSettings.Create());
}
