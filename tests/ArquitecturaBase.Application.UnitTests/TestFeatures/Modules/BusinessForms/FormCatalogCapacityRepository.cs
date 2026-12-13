using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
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

    // How many times a save read the whole catalog, and the option ids each partial read asked for (EC-7).
    public int FullReads { get; private set; }
    public List<Guid[]> ItemReads { get; } = [];

    public Task<List<BusinessFormCatalogItem>> ListItemsAsync(Guid id, CancellationToken cancellationToken)
    {
        FullReads++;
        return Task.FromResult(Items.Where(item => item.CatalogId == id).ToList());
    }

    public Task<List<BusinessFormCatalogItem>> ListItemsByIdAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken)
    {
        ItemReads.Add([.. itemIds]);
        return Task.FromResult(Items.Where(item => item.CatalogId == catalogId && itemIds.Contains(item.Id)).ToList());
    }

    public Task<List<BusinessFormCatalogItem>> ListActiveItemsHoldingAsync(Guid catalogId, IReadOnlyCollection<string> containmentJsons,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken cancellationToken)
    {
        var wanted = containmentJsons.Select(json => FormCatalogFieldPolicy.ReadValues(json).Single()).ToArray();
        return Task.FromResult(Items.Where(item => item.CatalogId == catalogId && item.IsActive && !exceptItemIds.Contains(item.Id)
            && wanted.Any(pair => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson).TryGetValue(pair.Key, out var value)
                && JsonElement.DeepEquals(value, pair.Value))).ToList());
    }

    public Task<FormCatalogItemFactsRow> FindItemFactsAsync(Guid catalogId, IReadOnlyCollection<string> codes,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken cancellationToken)
    {
        var items = Items.Where(item => item.CatalogId == catalogId).ToArray();
        var wanted = codes.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return Task.FromResult(new FormCatalogItemFactsRow(items.Length, items.Length == 0 ? 0 : items.Max(item => item.Position),
            items.Where(item => !exceptItemIds.Contains(item.Id) && wanted.Contains(item.Code)).Select(item => item.Code).ToArray()));
    }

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
