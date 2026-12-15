using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Settings;

/// <summary>
/// Ajustes del sistema. Es una tabla de una sola fila y la garantía es la clave primaria: siempre vale
/// <see cref="SingletonId"/>, así que un segundo INSERT choca con la PK. Es auditable porque un ajuste que decide
/// quién entra tiene que dejar rastro de quién lo cambió y cuándo (sección 5 del spec de la Fase 4).
/// Cada ajuste nuevo es una propiedad con su tipo y su migración, no un par clave-valor sin forma.
/// </summary>
public sealed class SystemSettings : Entity, IAuditable
{
    /// <summary>La clave de la única fila, como texto, para poder escribirla en el CHECK de la base.</summary>
    public const string SingletonIdValue = "00000000-0000-0000-0000-000000000001";

    /// <summary>La clave de la única fila.</summary>
    public static readonly Guid SingletonId = new(SingletonIdValue);

    public const string InitialCulture = "es";
    public const string InitialTimeZoneId = "America/Argentina/Buenos_Aires";
    public const int InitialPageSize = 20;

    public static bool IsSupportedCulture(string? culture) => culture is "es" or "en";

    public static bool IsSupportedPageSize(int size) => size is 10 or 20 or 50 or 100;

    // Para EF Core y para Create.
    private SystemSettings()
        : base(SingletonId)
    {
    }

    public RegistrationMode RegistrationMode { get; private set; }

    public string DefaultCulture { get; private set; } = InitialCulture;

    public string DefaultTimeZoneId { get; private set; } = InitialTimeZoneId;

    public int DefaultPageSize { get; private set; } = InitialPageSize;

    public long Revision { get; private set; } = 1;

    public string PrimaryColor { get; private set; } = AppearancePalette.InitialPrimaryColor;
    public string MenuColor { get; private set; } = AppearancePalette.InitialMenuColor;
    public string HeaderColor { get; private set; } = AppearancePalette.InitialHeaderColor;
    public string AlternateRowColor { get; private set; } = AppearancePalette.InitialAlternateRowColor;

    /// <summary>ME3-B: null until the administrator saves the appearance; meanwhile the accent derives from the menu.</summary>
    public string? MenuAccentColor { get; private set; }

    /// <summary>The accent the application paints: the saved one or, without it, the one derived from the menu.</summary>
    public string EffectiveMenuAccentColor => MenuAccentColor ?? AppearancePalette.DeriveMenuAccent(MenuColor);

    public string Font { get; private set; } = AppearanceFont.Initial;

    /// <summary>ME10: the own color of each piece set by hand (<see cref="AppearanceRole"/>), in upper case; the rest is automatic.</summary>
    public IReadOnlyDictionary<string, string> AppearanceOverrides { get; private set; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public string AppName { get; private set; } = SystemBranding.InitialAppName;
    public string EmailSenderName { get; private set; } = SystemBranding.InitialEmailSenderName;

    /// <summary>ME2: the private files of the logo and the icon, or null without them.</summary>
    public string? LogoFileKey { get; private set; }
    public string? IconFileKey { get; private set; }

    public int LoginAuditRetentionMonths { get; private set; } = IdentityRetentionPeriods.InitialLoginAuditMonths;
    public int LoginCodeRetentionDays { get; private set; } = IdentityRetentionPeriods.InitialLoginCodeDays;
    public int InvitationRetentionDays { get; private set; } = IdentityRetentionPeriods.InitialInvitationDays;

    public PrivateFileCleanupMode CleanupMode { get; private set; } = PrivateFileCleanupMode.Automatic;
    public PrivateFileCleanupFrequency CleanupFrequency { get; private set; } = PrivateFileCleanupFrequency.Hourly;
    public IReadOnlyDictionary<string, ScheduledJobPolicy> ScheduledJobs { get; private set; } =
        new Dictionary<string, ScheduledJobPolicy>(StringComparer.Ordinal);

    public DateTime CreatedAtUtc { get; private set; }

    public Guid? CreatedBy { get; private set; }

    public DateTime? ModifiedAtUtc { get; private set; }

    public Guid? ModifiedBy { get; private set; }

    public static SystemSettings Create(RegistrationMode registrationMode) =>
        new() { RegistrationMode = registrationMode };

    public ScheduledJobPolicy ScheduleFor(string jobId) =>
        ScheduledJobs.GetValueOrDefault(jobId, ScheduledJobPolicy.Default);

    public Result UpdateScheduledJobs(IReadOnlyDictionary<string, ScheduledJobPolicy> changes)
    {
        if (changes.Values.Any(policy => !policy.IsValid)) return SettingsErrors.JobScheduleInvalid;
        if (changes.All(change => ScheduleFor(change.Key) == change.Value)) return Result.Success();

        var updated = new Dictionary<string, ScheduledJobPolicy>(ScheduledJobs, StringComparer.Ordinal);
        foreach (var change in changes)
        {
            if (change.Value == ScheduledJobPolicy.Default) updated.Remove(change.Key);
            else updated[change.Key] = change.Value;
        }
        ScheduledJobs = updated;
        Revision++;
        return Result.Success();
    }

    public void SetRegistrationMode(RegistrationMode registrationMode)
    {
        RegistrationMode = registrationMode;
        Revision++;
    }

    public Result SetDefaultCulture(string culture)
    {
        if (!IsSupportedCulture(culture))
        {
            return SettingsErrors.CultureInvalid;
        }

        DefaultCulture = culture;
        Revision++;
        return Result.Success();
    }

    public Result SetDefaultPageSize(int size)
    {
        if (!IsSupportedPageSize(size))
        {
            return SettingsErrors.PageSizeInvalid;
        }

        DefaultPageSize = size;
        Revision++;
        return Result.Success();
    }

    /// <summary>The application validates the IANA identifier before changing it.</summary>
    public void SetDefaultTimeZoneId(string timeZoneId)
    {
        DefaultTimeZoneId = timeZoneId;
        Revision++;
    }

    /// <summary>Validates the pure rules before applying a group of settings with one revision.
    /// The application validates the IANA identifier and registration enum before calling this method.</summary>
    public Result Update(string? culture, string? timeZoneId, int? pageSize, RegistrationMode? registrationMode,
        AppearancePalette? appearance = null, SystemBranding? branding = null, IdentityRetentionPeriods? retention = null,
        string? font = null)
    {
        if (culture is not null && !IsSupportedCulture(culture))
        {
            return SettingsErrors.CultureInvalid;
        }

        if (pageSize is { } size && !IsSupportedPageSize(size))
        {
            return SettingsErrors.PageSizeInvalid;
        }

        if (appearance is { IsValid: false } || (font is not null && !AppearanceFont.IsSupported(font)))
        {
            return SettingsErrors.AppearanceInvalid;
        }

        if (branding is { IsValid: false })
        {
            return SettingsErrors.BrandingInvalid;
        }

        if (retention is { IsValid: false })
        {
            return SettingsErrors.RetentionInvalid;
        }

        if (appearance is not null)
        {
            PrimaryColor = appearance.PrimaryColor.ToUpperInvariant();
            MenuColor = appearance.MenuColor.ToUpperInvariant();
            HeaderColor = appearance.HeaderColor.ToUpperInvariant();
            AlternateRowColor = appearance.AlternateRowColor.ToUpperInvariant();
            MenuAccentColor = appearance.MenuAccentColor.ToUpperInvariant();
            AppearanceOverrides = (appearance.Overrides ?? new Dictionary<string, string>())
                .ToDictionary(own => own.Key, own => own.Value.ToUpperInvariant(), StringComparer.Ordinal);
        }

        if (font is not null) Font = font;

        if (branding?.Normalized() is { } presented)
        {
            AppName = presented.AppName;
            EmailSenderName = presented.EmailSenderName;
        }

        if (retention is not null)
        {
            LoginAuditRetentionMonths = retention.LoginAuditMonths;
            LoginCodeRetentionDays = retention.LoginCodeDays;
            InvitationRetentionDays = retention.InvitationDays;
        }

        if (culture is not null) DefaultCulture = culture;
        if (timeZoneId is not null) DefaultTimeZoneId = timeZoneId;
        if (pageSize is { } validSize) DefaultPageSize = validSize;
        if (registrationMode is { } mode) RegistrationMode = mode;
        Revision++;
        return Result.Success();
    }

    /// <summary>ME2b: points the logo or the icon to a new file, or clears it with null; one revision each time.</summary>
    public Result SetBrandImage(BrandImageKind kind, string? key)
    {
        if (key is not null && !BrandImage.IsKey(kind, key))
        {
            return kind == BrandImageKind.Logo ? SettingsErrors.LogoInvalid : SettingsErrors.IconInvalid;
        }

        if (kind == BrandImageKind.Logo) LogoFileKey = key;
        else IconFileKey = key;
        Revision++;
        return Result.Success();
    }
}
