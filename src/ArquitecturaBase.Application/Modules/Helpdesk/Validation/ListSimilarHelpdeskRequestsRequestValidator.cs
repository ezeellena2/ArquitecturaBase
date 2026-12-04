using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>El título para buscar pedidos parecidos, recortado: de 3 a 120 caracteres y guardable.</summary>
internal sealed class ListSimilarHelpdeskRequestsRequestValidator : AbstractValidator<ListSimilarHelpdeskRequestsRequest>
{
    public ListSimilarHelpdeskRequestsRequestValidator()
    {
        RuleFor(request => request.Title).Cascade(CascadeMode.Stop)
            .Must(title => (title?.Trim().Length ?? 0) >= HelpdeskRequest.MinSearchTermLength)
            .WithMessage(_ => ErrorMessages.Get(HelpdeskRequestErrors.SimilarTitleTooShort.Code))
            .Must(title => title!.Trim().Length <= HelpdeskRequest.MaxTitleLength)
            .WithMessage(_ => ErrorMessages.Get(HelpdeskRequestErrors.TitleTooLong.Code))
            .Must(title => StorableText.IsStorable(title!.Trim()))
            .WithMessage(_ => ErrorMessages.Get(HelpdeskRequestErrors.TitleInvalid.Code));
    }
}
