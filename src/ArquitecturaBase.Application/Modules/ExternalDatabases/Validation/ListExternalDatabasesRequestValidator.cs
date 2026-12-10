using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using FluentValidation;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Validation;

internal sealed class ListExternalDatabasesRequestValidator : PagedRequestValidator<ListExternalDatabasesRequest>
{
    private static readonly string[] statuses = ["active", "paused", "failed"];

    public ListExternalDatabasesRequestValidator() : base(ListExternalDatabasesRequest.SortableFields)
    {
        RuleFor(request => request.Status)
            .Must(status => status is null || statuses.Contains(status, StringComparer.Ordinal))
            .WithMessage(_ => ExternalDatabasesText.Get("StatusInvalid"));
    }
}
