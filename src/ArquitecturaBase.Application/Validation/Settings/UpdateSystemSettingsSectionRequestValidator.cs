using ArquitecturaBase.Application.Models.Settings;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Settings;
using FluentValidation;

namespace ArquitecturaBase.Application.Validation.Settings;

internal sealed class UpdateSystemSettingsSectionRequestValidator : AbstractValidator<UpdateSystemSettingsSectionRequest>
{
    public UpdateSystemSettingsSectionRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).GreaterThan(0).WithMessage(_ => ValidationMessages.SettingsRevisionInvalid);
        RuleFor(request => request).Must(HasSettings)
            .WithMessage(_ => ValidationMessages.SettingsRequired).OverridePropertyName("setting");
        RuleFor(request => request.DefaultCulture).Must(SystemSettings.IsSupportedCulture)
            .When(request => request.DefaultCulture is not null).WithMessage(_ => ValidationMessages.CultureInvalid);
        RuleFor(request => request.DefaultPageSize).Must(size => size.HasValue && SystemSettings.IsSupportedPageSize(size.Value))
            .When(request => request.DefaultPageSize.HasValue).WithMessage(_ => ValidationMessages.SettingsPageSizeInvalid);
        RuleFor(request => request.DefaultTimeZoneId).Must(IsKnownIanaZone)
            .When(request => request.DefaultTimeZoneId is not null).WithMessage(_ => ValidationMessages.TimeZoneInvalid);
        RuleFor(request => request.RegistrationMode).IsInEnum()
            .When(request => request.RegistrationMode.HasValue).WithMessage(_ => ValidationMessages.RegistrationModeInvalid);
        When(request => request.Appearance is not null, () =>
        {
            RuleFor(request => request.Appearance!.PrimaryColor).Must(AppearancePalette.IsValidColor)
                .WithMessage(_ => ValidationMessages.SettingsColorInvalid);
            RuleFor(request => request.Appearance!.MenuColor).Must(AppearancePalette.IsValidColor)
                .WithMessage(_ => ValidationMessages.SettingsColorInvalid);
            RuleFor(request => request.Appearance!.HeaderColor).Must(AppearancePalette.IsValidColor)
                .WithMessage(_ => ValidationMessages.SettingsColorInvalid);
            RuleFor(request => request.Appearance!.AlternateRowColor).Must(AppearancePalette.IsValidColor)
                .WithMessage(_ => ValidationMessages.SettingsColorInvalid);
            // ME3-B: the accent paints the current item's name on the menu, so it has to read as text there.
            RuleFor(request => request.Appearance!.MenuAccentColor).Cascade(CascadeMode.Stop)
                .Must(AppearancePalette.IsValidColor).WithMessage(_ => ValidationMessages.SettingsColorInvalid)
                .Must((request, accent) => !AppearancePalette.IsValidColor(request.Appearance!.MenuColor)
                    || AppearancePalette.HasReadableMenuAccent(accent, request.Appearance.MenuColor))
                .WithMessage(_ => ValidationMessages.SettingsMenuAccentContrast);
            RuleFor(request => request.Appearance!.Font).Must(AppearanceFont.IsSupported)
                .WithMessage(_ => ValidationMessages.SettingsFontInvalid);
            // ME10: each own piece says its problem in its row.
            RuleFor(request => request.Appearance!).Custom(ValidateOverrides);
        });
        // RC6-B: each field says its own problem; the domain repeats the rules before changing anything.
        When(request => request.Branding is not null, () =>
        {
            RuleFor(request => request.Branding!.AppName).Cascade(CascadeMode.Stop)
                .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(_ => ValidationMessages.Required)
                .MaximumLength(SystemBranding.MaxNameLength).WithMessage(_ => ValidationMessages.MaxLength)
                .Must(SystemBranding.IsValidName).WithMessage(_ => ValidationMessages.SettingsNameInvalid);
            RuleFor(request => request.Branding!.EmailSenderName).Cascade(CascadeMode.Stop)
                .Must(name => !string.IsNullOrWhiteSpace(name)).WithMessage(_ => ValidationMessages.Required)
                .MaximumLength(SystemBranding.MaxNameLength).WithMessage(_ => ValidationMessages.MaxLength)
                .Must(SystemBranding.IsValidName).WithMessage(_ => ValidationMessages.SettingsNameInvalid);
        });
        // RC1-A: the message names the range of each period, in the request's language.
        When(request => request.Retention is not null, () =>
        {
            RuleFor(request => request.Retention!.LoginAuditMonths)
                .InclusiveBetween(IdentityRetentionPeriods.MinLoginAuditMonths, IdentityRetentionPeriods.MaxLoginAuditMonths)
                .WithMessage(_ => ValidationMessages.NumberBetween);
            RuleFor(request => request.Retention!.LoginCodeDays)
                .InclusiveBetween(IdentityRetentionPeriods.MinLoginCodeDays, IdentityRetentionPeriods.MaxLoginCodeDays)
                .WithMessage(_ => ValidationMessages.NumberBetween);
            RuleFor(request => request.Retention!.InvitationDays)
                .InclusiveBetween(IdentityRetentionPeriods.MinInvitationDays, IdentityRetentionPeriods.MaxInvitationDays)
                .WithMessage(_ => ValidationMessages.NumberBetween);
        });
    }

    private static void ValidateOverrides(SystemAppearanceRequest appearance, ValidationContext<UpdateSystemSettingsSectionRequest> context)
    {
        var overrides = appearance.Overrides ?? new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (key, color) in overrides)
        {
            if (!AppearanceRole.IsKey(key)) context.AddFailure($"Appearance.Overrides.{key}", ValidationMessages.SettingsPieceUnknown);
            else if (!AppearancePalette.IsValidColor(color)) context.AddFailure($"Appearance.Overrides.{key}", ValidationMessages.SettingsColorInvalid);
        }

        var palette = new AppearancePalette(appearance.PrimaryColor, appearance.MenuColor, appearance.HeaderColor,
            appearance.AlternateRowColor, appearance.MenuAccentColor,
            overrides.Where(own => AppearanceRole.IsKey(own.Key) && AppearancePalette.IsValidColor(own.Value))
                .ToDictionary(own => own.Key, own => own.Value, StringComparer.Ordinal));
        foreach (var key in AppearanceRole.UnreadableKeys(palette))
        {
            context.AddFailure($"Appearance.Overrides.{key}", ValidationMessages.SettingsPieceContrast);
        }
    }

    private static bool HasSettings(UpdateSystemSettingsSectionRequest request) =>
        request.DefaultCulture is not null || request.DefaultTimeZoneId is not null
        || request.DefaultPageSize.HasValue || request.RegistrationMode.HasValue || request.Appearance is not null
        || request.Branding is not null || request.Retention is not null;

    private static bool IsKnownIanaZone(string? zone) => zone is not null
        && (zone == "UTC" || TimeZoneInfo.TryConvertIanaIdToWindowsId(zone, out _))
        && TimeZoneInfo.TryFindSystemTimeZoneById(zone, out _);
}
