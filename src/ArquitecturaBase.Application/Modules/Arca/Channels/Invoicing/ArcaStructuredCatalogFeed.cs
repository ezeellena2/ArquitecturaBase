using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;
using ArquitecturaBase.Application.Modules.Arca.Interfaces.Persistence.Connection;
using ArquitecturaBase.Application.Modules.Arca.Services.Connection;
using ArquitecturaBase.Domain.Modules.Arca;
using ArquitecturaBase.Domain.Modules.Arca.Invoicing;

namespace ArquitecturaBase.Application.Modules.Arca.Channels.Invoicing;

/// <summary>
/// ARCA as a feed of the forms catalogs: it reads a table of WSFEv1 with the ticket of the connection. Reading has no effect
/// outside the system; without a connection, a ticket or an answer it returns the stable code of why, and forms keeps what it had.
/// </summary>
internal sealed class ArcaStructuredCatalogFeed(
    IArcaConnectionReader connections,
    ArcaServiceSessionIssuer access,
    IArcaCatalogFeedCache cache,
    TimeProvider timeProvider) : IStructuredCatalogFeed
{
    public IReadOnlyList<StructuredFeedCatalog> Catalogs => ArcaCatalogFeedPolicy.Catalogs;

    public Task<bool> IsReadyAsync(CancellationToken cancellationToken) =>
        connections.ExistsActiveServiceAsync(ArcaCatalogFeedPolicy.Service, cancellationToken);

    public async Task<StructuredFeedReadResponse> ReadAsync(string catalogKey, CancellationToken cancellationToken)
    {
        if (ArcaCatalogFeedPolicy.Table(catalogKey) is null) return StructuredFeedReadResponse.Failed(ArcaInvoicingErrors.CatalogUnknown.Code);
        // A cached table still requires an active, authorized connection and a ticket that represents the company.
        var session = await access.OpenChosenAsync(ArcaCatalogFeedPolicy.Service, cancellationToken);
        if (session.IsFailure) return StructuredFeedReadResponse.Failed(session.Error.Code);
        var today = ArcaIssueDateWindow.Today(timeProvider.GetUtcNow().UtcDateTime);
        return await cache.ReadAsync(session.Value.Certificate.ConnectionId, catalogKey, today, cancellationToken);
    }
}
