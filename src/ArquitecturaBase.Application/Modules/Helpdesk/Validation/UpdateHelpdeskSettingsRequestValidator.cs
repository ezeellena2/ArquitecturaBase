using System.Globalization;
using System.Linq.Expressions;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>
/// Configuración › Soporte (SO33 and SO63): every number is required and within the entity's range, formatted in the request's language.
/// </summary>
internal sealed class UpdateHelpdeskSettingsRequestValidator : AbstractValidator<UpdateHelpdeskSettingsRequest>
{
    public UpdateHelpdeskSettingsRequestValidator()
    {
        RuleFor(request => request.ExpectedRevision).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(_ => ValidationMessages.Required)
            .GreaterThanOrEqualTo(0).WithMessage(_ => ValidationMessages.SettingsRevisionInvalid);

        Range(request => request.MaxVideoMiB, HelpdeskSettings.MaxVideoMiBRange);
        Range(request => request.MaxRecordingMinutes, HelpdeskSettings.MaxRecordingMinutesRange);
        Range(request => request.ClosedRequestRetentionDays, HelpdeskSettings.ClosedRequestRetentionDaysRange);
        Range(request => request.ConfirmationDays, HelpdeskSettings.ConfirmationDaysRange);
    }

    private void Range(Expression<Func<UpdateHelpdeskSettingsRequest, int?>> value, HelpdeskSettingRange range) =>
        RuleFor(value).Cascade(CascadeMode.Stop)
            .NotNull().WithMessage(_ => ValidationMessages.Required)
            .Must(number => range.Contains(number!.Value)).WithMessage(_ => OutOfRange(range));

    private static string OutOfRange(HelpdeskSettingRange range) =>
        DisplayNumbers.Format(CultureInfo.CurrentUICulture.Name, ErrorMessages.Get(HelpdeskSettingsErrors.OutOfRange.Code), range.Minimum, range.Maximum);
}
