using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

public interface IFormCatalogRepository
{
    Task LockAsync(Guid catalogId, CancellationToken cancellationToken);
    // F16: take the global definitions lock before removing individual options.
    Task LockDefinitionsAsync(CancellationToken cancellationToken);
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
    Task<List<BusinessFormCatalogItem>> ListItemsAsync(Guid catalogId, CancellationToken cancellationToken);
    void Add(BusinessFormCatalog catalog);
    void Remove(BusinessFormCatalog catalog);
    Task RemoveDependentsAsync(Guid catalogId, CancellationToken cancellationToken);
    void AddItems(IEnumerable<BusinessFormCatalogItem> items);
    void RemoveItems(IEnumerable<BusinessFormCatalogItem> items);
}
