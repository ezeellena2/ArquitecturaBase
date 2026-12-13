using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

public interface IFormCatalogRepository
{
    Task LockAsync(Guid catalogId, CancellationToken cancellationToken);
    // CP1-A: the lock of the folders, taken after the catalog lock when deleting an unused catalog.
    Task LockFoldersAsync(CancellationToken cancellationToken);

    /// <summary>The lock of a catalog a module feeds, by its key: it serializes creating it. Goes before <see cref="LockAsync"/>.</summary>
    Task LockKeyAsync(string key, CancellationToken cancellationToken);

    /// <summary>The id of the catalog with that key, if there is one; the caller takes its lock before reading it.</summary>
    Task<Guid?> FindIdByKeyAsync(string key, CancellationToken cancellationToken);
    Task<BusinessFormCatalog?> GetAsync(Guid id, CancellationToken cancellationToken);
    Task<BusinessFormCatalog?> GetForDeletionAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>The catalog this person created with that request id (F24), if any; the caller holds the key lock of the request.</summary>
    Task<BusinessFormCatalog?> GetByCreationRequestAsync(Guid actorId, Guid requestId, CancellationToken cancellationToken);
    Task<BusinessFormCatalog?> GetByProposalAsync(Guid proposalId, CancellationToken cancellationToken);
    /// <summary>Every option of the catalog, tracked: only for work over the whole catalog (CatalogFullLoadBoundaryTests).</summary>
    Task<List<BusinessFormCatalogItem>> ListItemsAsync(Guid catalogId, CancellationToken cancellationToken);

    /// <summary>The options of the catalog with these ids, tracked: what a save that keeps its fields changes (EC-7).</summary>
    Task<List<BusinessFormCatalogItem>> ListItemsByIdAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken);

    /// <summary>
    /// The active options of the catalog, other than <paramref name="exceptItemIds"/>, whose field values contain any of
    /// <paramref name="containmentJsons"/> (one canonical field value each), tracked: the ones a unique value could repeat (EC-7).
    /// </summary>
    Task<List<BusinessFormCatalogItem>> ListActiveItemsHoldingAsync(Guid catalogId, IReadOnlyCollection<string> containmentJsons,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken cancellationToken);

    /// <summary>How many options the catalog has, its last position and which of <paramref name="codes"/> (in any case) options
    /// other than <paramref name="exceptItemIds"/> hold, without loading them (EC-7).</summary>
    Task<FormCatalogItemFactsRow> FindItemFactsAsync(Guid catalogId, IReadOnlyCollection<string> codes,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken cancellationToken);
    void Add(BusinessFormCatalog catalog);
    void Remove(BusinessFormCatalog catalog);
    /// <summary>Deletes the options and folder memberships of a catalog nothing uses, one statement each, without loading them (EC-6).</summary>
    Task RemoveDependentsAsync(Guid catalogId, CancellationToken cancellationToken);
    void AddItems(IEnumerable<BusinessFormCatalogItem> items);
    void RemoveItems(IEnumerable<BusinessFormCatalogItem> items);
}
