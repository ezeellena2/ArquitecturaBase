using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Models.Connection;
using ArquitecturaBase.Application.Modules.Arca.Services.Connection;
using ArquitecturaBase.Domain.Modules.Arca;

namespace ArquitecturaBase.Application.Modules.Arca.Channels.Invoicing;

internal sealed class ArcaCatalogFeedSource(ArcaServiceSessionIssuer access, IArcaInvoicingClient client) : IArcaCatalogFeedSource
{
    public async Task<StructuredFeedReadResponse> ReadAsync(Guid connectionId, string catalogKey, DateOnly date, CancellationToken cancellationToken)
    {
        if (ArcaCatalogFeedPolicy.Table(catalogKey) is not { } table) return StructuredFeedReadResponse.Failed(ArcaInvoicingErrors.CatalogUnknown.Code);
        var session = await access.OpenChosenAsync(ArcaCatalogFeedPolicy.Service, cancellationToken, connectionId);
        if (session.IsFailure) return StructuredFeedReadResponse.Failed(session.Error.Code);

        var reply = await client.ListParametersAsync(session.Value.Certificate, session.Value.Ticket, table, cancellationToken);
        return reply is { Status: ArcaServiceCheckStatus.Ready, Value: { } rows }
            ? new StructuredFeedReadResponse(ArcaCatalogFeedPolicy.Items(catalogKey, rows, date))
            : StructuredFeedReadResponse.Failed(ArcaServiceSessionIssuer.Failure(reply.Status).Code);
    }
}
