using System.Diagnostics;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Domain.Settings;
using ArquitecturaBase.Infrastructure.Caching;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Infrastructure.Persistence.Readers;

/// <summary>
/// Registration mode, presentation and branding share one Redis snapshot for five minutes. The sign-in retention periods
/// are read directly from the database once per run. Factories read committed data in their own scope.
/// If Redis does not answer, the same projection is read from the database with the request's context, without caching
/// it (N9): the sign-in keeps working. Without the settings row both reads give the defaults, as the factory does. While
/// Redis is down every read goes to the database, so the log gets one Warning per process and per minute, with the
/// exception; the other reads go to Debug, without it.
/// </summary>
internal sealed partial class SystemSettingsReader(RedisCache cache, ApplicationDbContext dbContext, ILogger<SystemSettingsReader> logger)
    : ISystemSettingsReader
{
    private static readonly TimeSpan Expiration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan WarningWindow = TimeSpan.FromMinutes(1);

    // Stopwatch timestamp of the last Warning, shared by every read of the process; 0 before the first one.
    private static long lastWarning;

    public async Task<RegistrationMode> FindRegistrationModeAsync(CancellationToken cancellationToken) =>
        (await FindSnapshotAsync(cancellationToken)).Mode;

    public async Task<SystemPresentationResponse> FindPresentationAsync(CancellationToken cancellationToken)
    {
        var snapshot = await FindSnapshotAsync(cancellationToken);
        var brand = SystemBrandingResponse.Of(snapshot.AppName, snapshot.EmailSenderName, snapshot.LogoFileKey, snapshot.IconFileKey);
        return new SystemPresentationResponse(snapshot.DefaultCulture, snapshot.DefaultTimeZoneId, snapshot.DefaultPageSize,
            snapshot.Appearance, new SystemPresentationBrandResponse(brand.AppName, brand.LogoVersion, brand.IconVersion));
    }

    // RC6-B y EC-1: every email, invitation, PDF and brand-image ETag check reads the cached branding snapshot.
    public async Task<SystemBrandingResponse> FindBrandingAsync(CancellationToken cancellationToken)
    {
        var snapshot = await FindSnapshotAsync(cancellationToken);
        return SystemBrandingResponse.Of(snapshot.AppName, snapshot.EmailSenderName, snapshot.LogoFileKey, snapshot.IconFileKey);
    }

    public async Task<BrandImageMetadataRow?> FindBrandImageAsync(BrandImageKind kind, CancellationToken cancellationToken)
    {
        var snapshot = await FindSnapshotAsync(cancellationToken);
        var key = kind == BrandImageKind.Logo ? snapshot.LogoFileKey : snapshot.IconFileKey;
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

    private async Task<SystemSettingsSnapshot> FindSnapshotAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await cache.GetOrCreateInOwnScopeAsync<ApplicationDbContext, int, SystemSettingsSnapshot>(
                SystemSettingsCache.SnapshotKey, 0, static (db, _, token) => ReadSnapshotAsync(db, token),
                Expiration, cancellationToken);
        }
        catch (Exception exception) when (RedisCache.IsUnavailable(exception))
        {
            LogReadFromDatabase(exception);
            return await ReadSnapshotAsync(dbContext, cancellationToken);
        }
    }

    private static async Task<SystemSettingsSnapshot> ReadSnapshotAsync(ApplicationDbContext db, CancellationToken cancellationToken) =>
        await db.SystemSettings.AsNoTracking()
            .Select(settings => new SystemSettingsSnapshot(
                settings.RegistrationMode,
                settings.DefaultCulture,
                settings.DefaultTimeZoneId,
                settings.DefaultPageSize,
                settings.AppName,
                settings.EmailSenderName,
                settings.LogoFileKey,
                settings.IconFileKey,
                SystemAppearanceResponse.Of(settings.PrimaryColor, settings.MenuColor, settings.HeaderColor,
                    settings.AlternateRowColor, settings.MenuAccentColor, settings.Font, settings.AppearanceOverrides)))
            .FirstOrDefaultAsync(cancellationToken)
        ?? SystemSettingsSnapshot.Defaults;

    private sealed record SystemSettingsSnapshot(
        RegistrationMode Mode,
        string DefaultCulture,
        string DefaultTimeZoneId,
        int DefaultPageSize,
        string AppName,
        string EmailSenderName,
        string? LogoFileKey,
        string? IconFileKey,
        SystemAppearanceResponse Appearance)
    {
        public static SystemSettingsSnapshot Defaults { get; } = new(
            RegistrationMode.InviteOnly,
            SystemSettings.InitialCulture,
            SystemSettings.InitialTimeZoneId,
            SystemSettings.InitialPageSize,
            SystemBrandingResponse.Defaults.AppName,
            SystemBrandingResponse.Defaults.EmailSenderName,
            null,
            null,
            SystemAppearanceResponse.Defaults);
    }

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
