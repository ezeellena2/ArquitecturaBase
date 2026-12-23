using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Application.Resources;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Validation;

/// <summary>Página, tamaño y orden de la lista blanca, y los filtros sólo con los textos del contrato.</summary>
internal sealed class ListHelpdeskRequestsRequestValidator : PagedRequestValidator<ListHelpdeskRequestsRequest>
{
    public ListHelpdeskRequestsRequestValidator() : base(ListHelpdeskRequestsRequest.SortableFields)
    {
        RuleFor(request => request.Type).Must(type => type is null || HelpdeskRequestCodes.TypeOf(type) is not null)
            .WithMessage(_ => ErrorMessages.Get(HelpdeskRequestErrors.TypeInvalid.Code));
        RuleFor(request => request.States).Cascade(CascadeMode.Stop)
            .Must(states => states.All(HelpdeskRequestCodes.IsShownState)).WithMessage(_ => ErrorMessages.Get(HelpdeskRequestErrors.StateInvalid.Code))
            .FilterValues().OverridePropertyName("state");
        RuleFor(request => request.Scope)
            .Must(scope => scope is null or ListHelpdeskRequestsRequest.MineScope or ListHelpdeskRequestsRequest.AllScope)
            .WithMessage(_ => ErrorMessages.Get(HelpdeskRequestErrors.ScopeInvalid.Code));
    }
}
