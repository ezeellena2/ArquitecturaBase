using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>El texto de la respuesta, recortado: obligatorio, hasta el largo de la entidad y sólo con lo que Postgres guarda.</summary>
internal sealed class ReplyToHelpdeskRequestRequestValidator : AbstractValidator<ReplyToHelpdeskRequestRequest>
{
    public ReplyToHelpdeskRequestRequestValidator()
    {
        RuleFor(request => request.Text).Cascade(CascadeMode.Stop)
            .Must(text => text?.Trim().Length > 0).WithMessage(_ => Message(HelpdeskReplyErrors.TextRequired))
            .Must(text => text!.Trim().Length <= HelpdeskReply.MaxTextLength).WithMessage(_ => Message(HelpdeskReplyErrors.TextTooLong))
            .Must(text => StorableText.IsStorable(text!.Trim())).WithMessage(_ => Message(HelpdeskReplyErrors.TextInvalid));
    }

    private static string Message(Error error) => ErrorMessages.Get(error.Code);
}
