using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

internal sealed class FormCatalogCapacityRepository(BusinessFormCatalog? catalog = null,
    IEnumerable<BusinessFormCatalogItem>? items = null) : IFormCatalogRepository
{
    public BusinessFormCatalog? Catalog { get; private set; } = catalog;
    public List<BusinessFormCatalogItem> Items { get; } = items?.ToList() ?? [];
    public List<Guid> Locks { get; } = [];
    public List<string> LockSteps { get; } = [];
    public HashSet<Guid> CatalogsWithFolders { get; } = [];
    public Action? WhileLocking { get; set; }

    public Task LockKeyAsync(string key, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task LockDefinitionsAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LockSteps.Add("definitions");
        return Task.CompletedTask;
    }
    public Task LockFoldersAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        LockSteps.Add("folders");
        return Task.CompletedTask;
    }
    public Task<Guid?> FindIdByKeyAsync(string key, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    public Task LockAsync(Guid id, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Locks.Add(id);
        LockSteps.Add("catalog:" + id.ToString("N"));
        WhileLocking?.Invoke();
        return Task.CompletedTask;
    }

    public Task<BusinessFormCatalog?> GetAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult<BusinessFormCatalog?>(Catalog?.Id == id ? Catalog : null);

    public Task<BusinessFormCatalog?> GetForDeletionAsync(Guid id, CancellationToken cancellationToken) => GetAsync(id, cancellationToken);

    public Task<BusinessFormCatalog?> GetByCreationRequestAsync(Guid actorId, Guid requestId, CancellationToken ct) => Task.FromResult<BusinessFormCatalog?>(null);

    public Task<BusinessFormCatalog?> GetByProposalAsync(Guid proposalId, CancellationToken cancellationToken) =>
        Task.FromResult<BusinessFormCatalog?>(null);

    public Task<List<BusinessFormCatalogItem>> ListItemsAsync(Guid id, CancellationToken cancellationToken) =>
        Task.FromResult(Items.Where(item => item.CatalogId == id).ToList());

    public void Add(BusinessFormCatalog value) => Catalog = value;

    public void Remove(BusinessFormCatalog value)
    {
        if (Catalog?.Id == value.Id) Catalog = null;
    }

    public Task RemoveDependentsAsync(Guid catalogId, CancellationToken cancellationToken)
    {
        CatalogsWithFolders.Remove(catalogId);
        Items.RemoveAll(item => item.CatalogId == catalogId);
        return Task.CompletedTask;
    }

    public void AddItems(IEnumerable<BusinessFormCatalogItem> values) => Items.AddRange(values);
    public void RemoveItems(IEnumerable<BusinessFormCatalogItem> values) { foreach (var value in values.ToArray()) Items.Remove(value); }
}
