using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Caching;
using ArquitecturaBase.Infrastructure.Modules.WhatsApp.Caching;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

internal sealed class WhatsAppSettingsReader(ApplicationDbContext db, RedisCache cache, ILogger<WhatsAppSettingsReader> logger)
    : IWhatsAppSettingsReader
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);
    private static long lastWarning;

    public async Task<WhatsAppSettingsResponse> FindCachedAsync(CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null) return await FindAsync(cancellationToken);

        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, WhatsAppSettingsResponse>(
                WhatsAppSettingsCache.Key, 0, static (context, _, token) => ReadAsync(context, token), Expiration, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            WhatsAppCacheLog.Fallback(logger, ref lastWarning, "settings", exception);
            return await FindAsync(cancellationToken);
        }
    }

    public Task<WhatsAppSettingsResponse> FindAsync(CancellationToken cancellationToken) => ReadAsync(db, cancellationToken);

    private static async Task<WhatsAppSettingsResponse> ReadAsync(ApplicationDbContext context, CancellationToken cancellationToken) =>
        await context.Set<WhatsAppSettings>().AsNoTracking().Where(settings => settings.Id == WhatsAppSettings.SingletonId)
            .Select(settings => new WhatsAppSettingsResponse(settings.Revision, settings.FlowSessionLifetimeHours, settings.AllowedCountries,
                settings.MessageRetentionDays))
            .SingleOrDefaultAsync(cancellationToken) ?? WhatsAppSettingsResponse.Defaults;
}
