using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Interfaces.Integrations.Request;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// «Mis pedidos»: valida la consulta, lee los pedidos de quien pide o, con <c>scope=all</c> y <c>helpdesk.readall</c> (o
/// lo que lo incluye), los de todos con quién pidió cada uno. El nombre sólo va en «De todos».
/// </summary>
internal sealed class HelpdeskRequestQueryService(
    IRequestValidator validator,
    ICurrentUser currentUser,
    IPermissionService permissions,
    IHelpdeskRequestReader reader) : IHelpdeskRequestQueryService
{
    public async Task<Result<PagedResult<HelpdeskRequestListItemResponse>>> ListAsync(ListHelpdeskRequestsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;
        var userId = currentUser.UserId ?? throw new InvalidOperationException("Listing support requests needs a signed-in user.");
        var all = request.Scope == ListHelpdeskRequestsRequest.AllScope;
        if (all && !await permissions.HasPermissionAsync(userId, HelpdeskPermissions.ReadAll, cancellationToken))
        {
            return HelpdeskRequestErrors.ReadAllForbidden;
        }

        var page = await reader.ListAsync(request, all ? null : userId, cancellationToken);
        return new PagedResult<HelpdeskRequestListItemResponse>(
            [.. page.Items.Select(row => new HelpdeskRequestListItemResponse(row.Id, row.TicketKey, HelpdeskRequestCodes.Of(row.Type), row.Title,
                row.CreatedAtUtc, HelpdeskRequestCodes.Of(row.State), all ? row.RequesterName : null))],
            page.Page, page.PageSize, page.TotalCount);
    }
}
