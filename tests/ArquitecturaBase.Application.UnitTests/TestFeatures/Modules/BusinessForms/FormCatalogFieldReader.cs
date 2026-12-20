using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

internal sealed class FormCatalogFieldReader : IFormCatalogReader
{
    public int UsageReads { get; private set; }
    public int FullItemReads { get; private set; }
    public int SummaryReads { get; private set; }
    public bool SourceInUse { get; set; }
    public List<FormCatalogFieldUsageRow> Uses { get; } = [];
    public Dictionary<Guid, FormCatalogStoredRow> Catalogs { get; } = [];
    public Dictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>> Items { get; } = [];
    public Task<IReadOnlyList<FormCatalogFieldUsageRow>> ListFieldUsageAsync(Guid catalogId, IReadOnlyCollection<Guid> fieldIds, CancellationToken ct)
    {
        UsageReads++;
        return Task.FromResult<IReadOnlyList<FormCatalogFieldUsageRow>>(Uses.Where(use => fieldIds.Contains(use.FieldId)).ToArray());
    }
    public Task<bool> ExistsSourceUsageAsync(Guid catalogId, CancellationToken ct) => Task.FromResult(SourceInUse);
    public List<FormCatalogItemUsageRow> ItemUses { get; } = [];
    public List<Guid[]> ItemUseReads { get; } = [];
    public List<FormCatalogUsageRow> CatalogUses { get; } = [];
    public List<Guid[]> CatalogUseReads { get; } = [];
    public Task<IReadOnlyList<FormCatalogItemUsageRow>> ListItemUsesAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct)
    {
        ItemUseReads.Add([.. itemIds]);
        return Task.FromResult<IReadOnlyList<FormCatalogItemUsageRow>>(ItemUses.Where(use => itemIds.Contains(use.ItemId)).ToArray());
    }
    public Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken ct)
    {
        CatalogUseReads.Add([.. catalogIds]);
        return Task.FromResult<IReadOnlyList<FormCatalogUsageRow>>(CatalogUses.Where(use => catalogIds.Contains(use.CatalogId)).ToArray());
    }
    public async Task<IReadOnlyList<FormCatalogItemLabelRow>> ListItemLabelsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        (await ListItemsByIdsAsync(itemIds, catalogIds, cancellationToken)).Select(item => item.ToLabel()).ToArray();

    // The source option ids each partial read asked for (EC-7).
    public List<Guid[]> SourceItemReads { get; } = [];

    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken)
    {
        SourceItemReads.Add([.. itemIds]);
        return Task.FromResult<IReadOnlyList<FormCatalogStoredItemRow>>(Items.Where(pair => catalogIds.Contains(pair.Key)).SelectMany(pair => pair.Value).Where(item => itemIds.Contains(item.Id)).ToArray());
    }
    public Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken cancellationToken) =>
        Task.FromResult(Items.GetValueOrDefault(catalogId)?.Any(item => item.Id == itemId && item.IsActive) == true);
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListAllItemsAsync(Guid catalogId, CancellationToken ct)
    {
        FullItemReads++;
        return Task.FromResult(Items.GetValueOrDefault(catalogId) ?? (IReadOnlyList<FormCatalogStoredItemRow>)[]);
    }
    public async Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
        CancellationToken cancellationToken)
    {
        SummaryReads++;
        // A save reads its detail after the commit (EC-7); a test that does not register the catalog reads it empty.
        if (!Catalogs.TryGetValue(catalogId, out var catalog))
            return new(request.FieldIds.ToDictionary(id => id, _ => 0), new FormCatalogPresentationCheckResponse(request.Cultures
                .Select(language => new FormCatalogPresentationCultureCheckResponse(language.Culture, 0, [], 0, [])).ToArray()));
        var fields = FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson);
        var presentation = RequestedPresentation(request);
        var items = Items.GetValueOrDefault(catalogId) ?? [];
        var values = items.Select(item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson)).ToArray();
        var counts = request.FieldIds.ToDictionary(id => id, id => values.Count(value => value.ContainsKey(id.ToString("D"))));
        var sources = await FormCatalogFieldPresentation.ReferencedChoicesAsync(fields, values, this, cancellationToken);
        var check = FormCatalogFieldPresentation.Check(presentation, fields, items, sources, catalog.ValueType,
            request.Cultures.Select(language => language.Culture).ToArray(), values);
        return new(counts, check);
    }

    public static FormCatalogPresentation? RequestedPresentation(FormCatalogSummaryReadRequest request)
    {
        return request.Parts is null ? null : new FormCatalogPresentation(Parts("title"), Parts("description"));
        string[] Parts(string kind) => request.Parts!.Where(part => part.Kind == kind).OrderBy(part => part.Position).Select(part => part.Key).ToArray();
    }
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListOfferItemsAsync(Guid catalogId, CancellationToken ct, string? fieldValueContainmentJson = null, int limit = 201) => throw new NotSupportedException();
    public async Task<FormCatalogSourceRow?> FindSourceAsync(Guid id, CancellationToken ct) =>
        await FindAsync(id, ct) is { } row ? FormCatalogSourceRow.From(row) : null;
    public Task<FormCatalogStoredRow?> FindAsync(Guid id, CancellationToken ct) => Task.FromResult(Catalogs.GetValueOrDefault(id));
    public Task<FormCatalogsPageResponse> FindPageAsync(ListFormCatalogsRequest request, bool canEdit, bool canReadForms, CancellationToken ct, bool canReadRecords = false, bool canReadPersonAttributes = false) => throw new NotSupportedException();
    public Task<int> CountUsageAsync(Guid catalogId, CancellationToken ct) => Task.FromResult(0);
    public Task<int> CountActiveItemsAsync(Guid catalogId, CancellationToken ct) => throw new NotSupportedException();
    public Task<PagedResult<FormRuleConditionChoiceResponse>> ListConditionChoicesAsync(Guid catalogId, ListFormCatalogItemsRequest request,
        CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<long?> FindItemsRevisionAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<PagedResult<FormCatalogItemResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken ct) => throw new NotSupportedException();
    public Task<FormCatalogMaximumOfferRow> FindMaximumOfferSizeAsync(Guid catalogId, string? fixedContainmentJson,
        IReadOnlyCollection<Guid> personFieldIds, CancellationToken cancellationToken, Guid? groupByFieldId = null) => throw new NotSupportedException();
}
