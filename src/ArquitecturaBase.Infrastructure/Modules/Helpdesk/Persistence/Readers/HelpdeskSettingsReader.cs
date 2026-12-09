using System.Diagnostics;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.Helpdesk.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.Helpdesk.Persistence.Readers;

internal sealed partial class HelpdeskSettingsReader(ApplicationDbContext dbContext, RedisCache cache, ILogger<HelpdeskSettingsReader> logger)
    : IHelpdeskSettingsReader
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);
    private static long lastWarning;

    public async Task<HelpdeskSettingsResponse> FindAsync(CancellationToken cancellationToken)
    {
        if (dbContext.Database.CurrentTransaction is not null)
            return await ReadAsync(dbContext, cancellationToken);

        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, HelpdeskSettingsResponse>(
                HelpdeskSettingsCache.Key, 0, static (db, _, token) => ReadAsync(db, token), Expiration, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            var previous = Interlocked.Read(ref lastWarning);
            var now = Stopwatch.GetTimestamp();
            if ((previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= WarningWindow)
                && Interlocked.CompareExchange(ref lastWarning, now, previous) == previous)
                LogReadFromDatabase(logger, exception);
            return await ReadAsync(dbContext, cancellationToken);
        }
    }

    private static async Task<HelpdeskSettingsResponse> ReadAsync(ApplicationDbContext db, CancellationToken cancellationToken) =>
        await db.Set<HelpdeskSettings>().AsNoTracking().Where(settings => settings.Id == HelpdeskSettings.SingletonId)
            .Select(settings => new HelpdeskSettingsResponse(settings.MaxVideoMiB, settings.MaxRecordingMinutes,
                settings.ClosedRequestRetentionDays, settings.ConfirmationDays, settings.Revision))
            .SingleOrDefaultAsync(cancellationToken) ?? HelpdeskSettingsResponse.From(HelpdeskSettings.Create());

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond. Helpdesk settings were read from PostgreSQL.")]
    private static partial void LogReadFromDatabase(ILogger logger, Exception exception);
}
