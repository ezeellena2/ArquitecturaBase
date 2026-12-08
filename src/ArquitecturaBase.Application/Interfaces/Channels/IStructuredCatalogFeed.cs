using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// The lists an installed module keeps for the forms catalogs, such as the tables of a tax agency. Forms keeps a read-only local
/// copy of each (an External catalog) in the system folder the feed names, and asks again once a day: reading has no effect
/// outside the system. An optional collection: without feeds there are no External catalogs. Keys are stable and unique.
/// </summary>
public interface IStructuredCatalogFeed
{
    IReadOnlyList<StructuredFeedCatalog> Catalogs { get; }

    /// <summary>
    /// MW6 (H14): whether this feed is configured and ready to create catalogs that do not exist yet, so unconfigured modules exit
    /// with a lightweight check instead of probing every declared catalog key.
    /// </summary>
    Task<bool> IsReadyAsync(CancellationToken cancellationToken) => Task.FromResult(true);

    /// <summary>The current items of one of its catalogs, or a stable failure code when it cannot read them now.</summary>
    Task<StructuredFeedReadResponse> ReadAsync(string catalogKey, CancellationToken cancellationToken);
}
