using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Modules.Arca.Interfaces.Integrations.Invoicing;

/// <summary>Reads the current WSFEv1 table from a scope that obtains its own ticket.</summary>
public interface IArcaCatalogFeedSource
{
    Task<StructuredFeedReadResponse> ReadAsync(Guid connectionId, string catalogKey, DateOnly date, CancellationToken cancellationToken);
}
