using System.Diagnostics;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Persistence.Readers;

/// <summary>
/// Registration mode, presentation and branding in Redis for at most one minute; the sign-in retention periods straight from
/// the database, because the retention reads them once per run. Factories read committed data in their own scope.
/// If Redis does not answer, the same projection is read from the database with the request's context, without caching
/// it (N9): the sign-in keeps working. Without the settings row both reads give the defaults, as the factory does. While
/// Redis is down every read goes to the database, so the log gets one Warning per process and per minute, with the
/// exception; the other reads go to Debug, without it.
/// </summary>
internal sealed partial class SystemSettingsReader(RedisCache cache, ApplicationDbContext dbContext, ILogger<SystemSettingsReader> logger)
    : ISystemSettingsReader
{
    private static readonly TimeSpan Expiration = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);

    // Stopwatch timestamp of the last Warning, shared by every read of the process; 0 before the first one.
    private static long lastWarning;

    public async Task<SystemPresentationResponse> FindPresentationAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, SystemPresentationResponse>(
                SystemSettingsCache.PresentationKey, 0, static (db, _, token) => ReadPresentationAsync(db, token),
                Expiration, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            LogReadFromDatabase(exception);
            return await ReadPresentationAsync(dbContext, cancellationToken);
        }
    }

    public async Task<RegistrationMode> FindRegistrationModeAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, RegistrationMode>(
                SystemSettingsCache.CacheKey, 0, static (db, _, token) => ReadRegistrationModeAsync(db, token),
                Expiration, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            LogReadFromDatabase(exception);
            return await ReadRegistrationModeAsync(dbContext, cancellationToken);
        }
    }

    // RC6-B y EC-1: every email, invitation, PDF and brand-image ETag check reads the cached branding snapshot.
    public async Task<SystemBrandingResponse> FindBrandingAsync(CancellationToken cancellationToken)
    {
        var cached = await FindCachedBrandingAsync(cancellationToken);
        return SystemBrandingResponse.Of(cached.AppName, cached.EmailSenderName, cached.LogoFileKey, cached.IconFileKey);
    }

    public async Task<BrandImageMetadataRow?> FindBrandImageAsync(BrandImageKind kind, CancellationToken cancellationToken)
    {
        var cached = await FindCachedBrandingAsync(cancellationToken);
        var key = kind == BrandImageKind.Logo ? cached.LogoFileKey : cached.IconFileKey;
        return BrandImage.IsKey(kind, key)
            ? new BrandImageMetadataRow(key, BrandImage.ContentTypeOf(key), BrandImage.VersionOf(key))
            : null;
    }

    // RC1-A: once per run, so without the cache; what the administrator saved counts from the next run.
    public async Task<IdentityRetentionResponse> FindIdentityRetentionAsync(CancellationToken cancellationToken) =>
        await dbContext.SystemSettings.AsNoTracking()
            .Select(settings => new IdentityRetentionResponse(settings.LoginAuditRetentionMonths, settings.LoginCodeRetentionDays,
                settings.InvitationRetentionDays))
            .FirstOrDefaultAsync(cancellationToken) ?? IdentityRetentionResponse.Defaults;

    private async Task<CachedSystemBranding> FindCachedBrandingAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, CachedSystemBranding>(
                SystemSettingsCache.BrandingKey, 0, static (db, _, token) => ReadCachedBrandingAsync(db, token),
                Expiration, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            LogReadFromDatabase(exception);
            return await ReadCachedBrandingAsync(dbContext, cancellationToken);
        }
    }

    private static async Task<CachedSystemBranding> ReadCachedBrandingAsync(ApplicationDbContext db, CancellationToken cancellationToken) =>
        await db.SystemSettings.AsNoTracking()
            .Select(settings => new CachedSystemBranding(
                settings.AppName,
                settings.EmailSenderName,
                settings.LogoFileKey,
                settings.IconFileKey))
            .FirstOrDefaultAsync(cancellationToken)
        ?? CachedSystemBranding.Defaults;

    internal sealed record CachedSystemBranding(
        string AppName,
        string EmailSenderName,
        string? LogoFileKey,
        string? IconFileKey)
    {
        public static CachedSystemBranding Defaults { get; } = new(
            SystemBrandingResponse.Defaults.AppName,
            SystemBrandingResponse.Defaults.EmailSenderName,
            null,
            null);
    }

    // ME7: the sign-in and the shell paint the name, the logo and the icon before the session, like the colors.
    private static async Task<SystemPresentationResponse> ReadPresentationAsync(ApplicationDbContext db, CancellationToken cancellationToken)
    {
        var row = await db.SystemSettings.AsNoTracking()
            .Select(settings => new
            {
                settings.DefaultCulture, settings.DefaultTimeZoneId, settings.DefaultPageSize, settings.PrimaryColor, settings.MenuColor,
                settings.HeaderColor, settings.AlternateRowColor, settings.MenuAccentColor, settings.Font, settings.AppName,
                settings.LogoFileKey, settings.IconFileKey, settings.AppearanceOverrides,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (row is null) return SystemPresentationResponse.Defaults;
        var brand = SystemBrandingResponse.Of(row.AppName, string.Empty, row.LogoFileKey, row.IconFileKey);
        return new SystemPresentationResponse(row.DefaultCulture, row.DefaultTimeZoneId, row.DefaultPageSize,
            SystemAppearanceResponse.Of(row.PrimaryColor, row.MenuColor, row.HeaderColor, row.AlternateRowColor, row.MenuAccentColor, row.Font,
                row.AppearanceOverrides),
            new SystemPresentationBrandResponse(row.AppName, brand.LogoVersion, brand.IconVersion));
    }

    // Without the row, default(RegistrationMode) is InviteOnly: the closed mode.
    private static Task<RegistrationMode> ReadRegistrationModeAsync(ApplicationDbContext db, CancellationToken cancellationToken) =>
        db.SystemSettings.AsNoTracking()
            .Select(settings => settings.RegistrationMode).FirstOrDefaultAsync(cancellationToken);

    private void LogReadFromDatabase(Exception exception)
    {
        if (TryOpenWarningWindow(ref lastWarning, Stopwatch.GetTimestamp(), WarningWindow))
        {
            ReadFromDatabase(logger, exception);
        }
        else
        {
            ReadFromDatabaseAgain(logger);
        }
    }

    /// <summary>
    /// True for the first read of a window: none before, or the last Warning at least <paramref name="window"/> ago (in
    /// Stopwatch timestamps). Of the reads that race for a new window only the one that swaps the timestamp gets it.
    /// </summary>
    internal static bool TryOpenWarningWindow(ref long last, long now, TimeSpan window)
    {
        var previous = Interlocked.Read(ref last);
        return (previous == 0 || Stopwatch.GetElapsedTime(previous, now) >= window)
            && Interlocked.CompareExchange(ref last, now, previous) == previous;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Redis did not respond: the system settings were read from the database.")]
    private static partial void ReadFromDatabase(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Debug,
        Message = "Redis did not respond again: the system settings were read from the database; the Warning comes once a minute.")]
    private static partial void ReadFromDatabaseAgain(ILogger logger);
}
