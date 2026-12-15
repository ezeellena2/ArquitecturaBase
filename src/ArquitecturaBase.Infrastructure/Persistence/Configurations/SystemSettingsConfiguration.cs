using System.Text.Json;
using System.Text.Json.Serialization;
using ArquitecturaBase.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace ArquitecturaBase.Infrastructure.Persistence.Configurations;

/// <summary>
/// Tabla de una sola fila. La clave primaria ya lo garantiza desde el modelo; el CHECK lo garantiza también contra
/// un INSERT hecho a mano en la base. El modo se guarda como texto, como el método de ingreso en LoginAudits: se
/// lee de una consulta SQL sin tener que traducir un número.
/// </summary>
internal sealed class SystemSettingsConfiguration : IEntityTypeConfiguration<SystemSettings>
{
    public const int RegistrationModeMaxLength = 20;
    public const string SingleRowConstraintName = "CK_SystemSettings_SingleRow";

    public void Configure(EntityTypeBuilder<SystemSettings> builder)
    {
        builder.Property(settings => settings.RegistrationMode)
            .HasConversion<string>()
            .HasMaxLength(RegistrationModeMaxLength);

        builder.Property(settings => settings.DefaultCulture).HasMaxLength(5).HasDefaultValue(SystemSettings.InitialCulture);
        builder.Property(settings => settings.DefaultTimeZoneId).HasMaxLength(100).HasDefaultValue(SystemSettings.InitialTimeZoneId);
        builder.Property(settings => settings.DefaultPageSize).HasDefaultValue(SystemSettings.InitialPageSize);
        builder.Property(settings => settings.Revision).HasDefaultValue(1L).IsConcurrencyToken();
        builder.Property(settings => settings.PrimaryColor).HasMaxLength(AppearancePalette.ColorLength).HasDefaultValue(AppearancePalette.InitialPrimaryColor);
        builder.Property(settings => settings.MenuColor).HasMaxLength(AppearancePalette.ColorLength).HasDefaultValue(AppearancePalette.InitialMenuColor);
        builder.Property(settings => settings.HeaderColor).HasMaxLength(AppearancePalette.ColorLength).HasDefaultValue(AppearancePalette.InitialHeaderColor);
        builder.Property(settings => settings.AlternateRowColor).HasMaxLength(AppearancePalette.ColorLength).HasDefaultValue(AppearancePalette.InitialAlternateRowColor);
        // ME3-B: null until the appearance is saved again, so an installation keeps the accent it had (derived from the menu).
        builder.Property(settings => settings.MenuAccentColor).HasMaxLength(AppearancePalette.ColorLength);
        builder.Property(settings => settings.Font).HasMaxLength(AppearanceFont.MaxLength).HasDefaultValue(AppearanceFont.Initial);
        builder.Ignore(settings => settings.EffectiveMenuAccentColor);
        // ME10: the own piece colors as a jsonb object; the row saved before reads none (every piece automatic).
        builder.Property(settings => settings.AppearanceOverrides).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb")
            .HasConversion(
                value => JsonSerializer.Serialize(value, JsonOptions),
                value => Read(value),
                new ValueComparer<IReadOnlyDictionary<string, string>>(
                    (left, right) => JsonSerializer.Serialize(left, JsonOptions) == JsonSerializer.Serialize(right, JsonOptions),
                    value => JsonSerializer.Serialize(value, JsonOptions).GetHashCode(StringComparison.Ordinal),
                    value => new Dictionary<string, string>(value, StringComparer.Ordinal)));
        // RC6-B and RC1-A: the row saved before reads the values the installation had in its configuration.
        builder.Property(settings => settings.AppName).HasMaxLength(SystemBranding.MaxNameLength).HasDefaultValue(SystemBranding.InitialAppName);
        builder.Property(settings => settings.EmailSenderName).HasMaxLength(SystemBranding.MaxNameLength).HasDefaultValue(SystemBranding.InitialEmailSenderName);
        builder.Property(settings => settings.LogoFileKey).HasMaxLength(BrandImage.MaxKeyLength);
        builder.Property(settings => settings.IconFileKey).HasMaxLength(BrandImage.MaxKeyLength);
        builder.Property(settings => settings.LoginAuditRetentionMonths).HasDefaultValue(IdentityRetentionPeriods.InitialLoginAuditMonths);
        builder.Property(settings => settings.LoginCodeRetentionDays).HasDefaultValue(IdentityRetentionPeriods.InitialLoginCodeDays);
        builder.Property(settings => settings.InvitationRetentionDays).HasDefaultValue(IdentityRetentionPeriods.InitialInvitationDays);
        builder.Property(settings => settings.CleanupMode).HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(PrivateFileCleanupMode.Automatic);
        builder.Property(settings => settings.CleanupFrequency).HasConversion<string>().HasMaxLength(20)
            .HasDefaultValue(PrivateFileCleanupFrequency.Hourly);
        builder.Property(settings => settings.ScheduledJobs).HasColumnType("jsonb").HasDefaultValueSql("'{}'::jsonb")
            .HasConversion(
                value => JsonSerializer.Serialize(value, ScheduleJsonOptions),
                value => ReadSchedules(value),
                new ValueComparer<IReadOnlyDictionary<string, ScheduledJobPolicy>>(
                    (left, right) => JsonSerializer.Serialize(left, ScheduleJsonOptions) == JsonSerializer.Serialize(right, ScheduleJsonOptions),
                    value => JsonSerializer.Serialize(value, ScheduleJsonOptions).GetHashCode(StringComparison.Ordinal),
                    value => new Dictionary<string, ScheduledJobPolicy>(value, StringComparer.Ordinal)));

        builder.ToTable(table => table.HasCheckConstraint(
            SingleRowConstraintName,
            "\"Id\" = '" + SystemSettings.SingletonIdValue + "'"));
    }

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly JsonSerializerOptions ScheduleJsonOptions = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter() } };

    private static Dictionary<string, ScheduledJobPolicy> ReadSchedules(string json) =>
        new(JsonSerializer.Deserialize<Dictionary<string, ScheduledJobPolicy>>(json, ScheduleJsonOptions)!, StringComparer.Ordinal);

    private static Dictionary<string, string> Read(string json) =>
        new Dictionary<string, string>(JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions)!, StringComparer.Ordinal);
}
