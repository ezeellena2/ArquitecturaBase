using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>
/// Valida la adhesión con «A mí también me pasa»: texto opcional hasta 4000 caracteres y guardable en Postgres, y la pantalla y el
/// último error con las mismas reglas que el alta del pedido.
/// </summary>
internal sealed class JoinHelpdeskRequestRequestValidator : AbstractValidator<JoinHelpdeskRequestRequest>
{
    public JoinHelpdeskRequestRequestValidator()
    {
        RuleFor(request => request.Text).Cascade(CascadeMode.Stop)
            .Must(text => (text?.Trim().Length ?? 0) <= HelpdeskReply.MaxTextLength)
            .WithMessage(_ => Message(HelpdeskReplyErrors.TextTooLong))
            .Must(text => text is null || text.Trim().Length == 0 || StorableText.IsStorable(text.Trim()))
            .WithMessage(_ => Message(HelpdeskReplyErrors.TextInvalid));

        RuleFor(request => request.ScreenName)
            .Must(name => !string.IsNullOrWhiteSpace(name) && name.Length <= HelpdeskRequest.MaxScreenNameLength && StorableText.IsStorable(name))
            .WithMessage(_ => Message(HelpdeskRequestErrors.ScreenInvalid));

        RuleFor(request => request.ScreenPath)
            .Must(CreateHelpdeskRequestRequestValidator.IsValidScreenPath)
            .WithMessage(_ => Message(HelpdeskRequestErrors.ScreenInvalid));

        RuleFor(request => request.LastTraceId)
            .Must(CreateHelpdeskRequestRequestValidator.IsValidTraceId)
            .WithMessage(_ => Message(HelpdeskRequestErrors.TraceIdInvalid));
    }

    private static string Message(Error error) => ErrorMessages.Get(error.Code);
}
