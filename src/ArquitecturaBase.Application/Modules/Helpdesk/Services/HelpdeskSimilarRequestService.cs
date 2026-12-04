using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Helpdesk.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Helpdesk.Models;
using ArquitecturaBase.Domain.Modules.Helpdesk;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Services;

/// <summary>
/// Busca en la base de la instalación hasta <see cref="MaxResults"/> pedidos abiertos parecidos al título que se escribe en
/// «Nuevo pedido» (ADR 0036, fase 4). Nunca consulta a Jira; sin palabras de al menos tres caracteres devuelve la lista vacía.
/// </summary>
internal sealed class HelpdeskSimilarRequestService(
    IRequestValidator validator,
    IHelpdeskRequestReader reader,
    ILogger<HelpdeskSimilarRequestService> logger) : IHelpdeskSimilarRequestService
{
    public const int MaxResults = 3;

    public Task<Result<IReadOnlyList<HelpdeskSimilarRequestResponse>>> ListAsync(
        ListSimilarHelpdeskRequestsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return OperationLog.RunAsync<Result<IReadOnlyList<HelpdeskSimilarRequestResponse>>>(logger, "ListSimilarHelpdeskRequests", async () =>
        {
            if (await validator.ValidateAsync(request, cancellationToken) is { } validationError) return validationError;

            var terms = HelpdeskRequest.SearchTermsOf(request.Title);
            if (terms.Count == 0) return Array.Empty<HelpdeskSimilarRequestResponse>();

            var rows = await reader.ListSimilarAsync(terms, MaxResults, cancellationToken);
            IReadOnlyList<HelpdeskSimilarRequestResponse> responses =
            [
                .. rows.Select(row => new HelpdeskSimilarRequestResponse(
                    row.Id,
                    row.TicketKey,
                    row.Title,
                    HelpdeskRequestCodes.Shown(row.State, row.TicketStatus))),
            ];
            return Result.Success(responses);
        });
    }
}
