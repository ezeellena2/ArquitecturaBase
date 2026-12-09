using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;

public interface IArcaCatalogFeedCache
{
    Task<StructuredFeedReadResponse> ReadAsync(Guid connectionId, string catalogKey, DateOnly date, CancellationToken cancellationToken);
}
