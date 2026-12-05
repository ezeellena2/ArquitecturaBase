using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>
/// «¿Se arregló?» (fase 6): la elección es obligatoria y «Sigue pasando» pide lo que sigue pasando, recortado, que entra en la
/// respuesta con «Sigue pasando. » adelante y sólo con lo que Postgres guarda. Con «Se arregló» el texto no se usa.
/// </summary>
internal sealed class ConfirmHelpdeskRequestRequestValidator : AbstractValidator<ConfirmHelpdeskRequestRequest>
{
    /// <summary>Lo que entra de «Sigue pasando», contando el prefijo que suma la respuesta.</summary>
    public static readonly int MaxStillHappeningLength = HelpdeskReply.MaxTextLength - HelpdeskReply.StillHappeningPrefix.Length;

    public ConfirmHelpdeskRequestRequestValidator()
    {
        RuleFor(request => request.Fixed).NotNull().WithMessage(_ => ValidationMessages.Required);

        When(request => request.Fixed == false, () =>
            RuleFor(request => request.Text).Cascade(CascadeMode.Stop)
                .Must(text => text?.Trim().Length > 0).WithMessage(_ => Message(HelpdeskReplyErrors.TextRequired))
                .Must(text => text!.Trim().Length <= MaxStillHappeningLength).WithMessage(_ => Message(HelpdeskReplyErrors.TextTooLong))
                .Must(text => StorableText.IsStorable(text!.Trim())).WithMessage(_ => Message(HelpdeskReplyErrors.TextInvalid)));
    }

    private static string Message(Error error) => ErrorMessages.Get(error.Code);
}
