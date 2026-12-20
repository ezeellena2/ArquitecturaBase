using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

internal sealed class FormPublicationMultipleCatalogFixture : IFormCatalogReader
{
    public Guid CatalogId { get; } = Guid.CreateVersion7();
    public string Kind { get; set; } = "Manual";
    public bool IsActive { get; set; } = true;
    public bool Missing { get; set; }
    public int ActiveItems { get; set; }
    public int FullItemReads { get; private set; }
    public int SummaryReads { get; private set; }
    public List<Guid> CatalogReads { get; } = [];
    public List<Guid> CountReads { get; } = [];
    public FormCatalogPersonReader People { get; } = new();
    public IReadOnlyList<BusinessFormCatalogField> Fields { get; set; } = [];
    public FormCatalogPresentation? Presentation { get; set; }
    public IReadOnlyList<FormCatalogStoredItemRow> Items { get; set; } = [];
    public Dictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>> Sources { get; } = [];
    public FormCatalogMaximumOfferRow Maximum { get; set; } = new(0, "{}");
    public List<(string? Fixed, Guid[] Fields, Guid? GroupBy)> MaximumReads { get; } = [];

    public FormPublicationGuard Guard => new(null!, this, null!, new FakeFormSettingsReader(), People, new(this), new FormConversationGuard([]));
    public CanonicalFormField Field(string type = "multiChoice")
    {
        var id = Guid.CreateVersion7();
        return new(id, "field_" + id.ToString("N"), type, new Dictionary<string, string> { ["es"] = "Opciones" },
            null, true, null, null, new(CatalogId), Selection: type == "multiChoice" ? new(1, 3) : null);
    }

    public async Task<FormCatalogSourceRow?> FindSourceAsync(Guid id, CancellationToken ct) =>
        await FindAsync(id, ct) is { } row ? FormCatalogSourceRow.From(row) : null;
    public Task<FormCatalogStoredRow?> FindAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); CatalogReads.Add(id);
        return Task.FromResult<FormCatalogStoredRow?>(Missing ? null : new(CatalogId, "CATALOG", "{}", "{}", "es", Kind,
            1, IsActive, DateTime.UnixEpoch, null, null, null, ActiveItems,
            FieldsJson: Fields.Count == 0 ? null : FormDraftPolicy.Serialize(Fields), PresentationJson: Presentation is null ? null : FormDraftPolicy.Serialize(Presentation)));
    }
    public Task<int> CountActiveItemsAsync(Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested(); CountReads.Add(id); return Task.FromResult(ActiveItems);
    }
    public async Task<IReadOnlyList<FormCatalogItemLabelRow>> ListItemLabelsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        (await ListItemsByIdsAsync(itemIds, catalogIds, cancellationToken)).Select(item => item.ToLabel()).ToArray();

    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormCatalogStoredItemRow>>(catalogIds.SelectMany(id => id == CatalogId ? Items : Sources.GetValueOrDefault(id) ?? []).Where(item => itemIds.Contains(item.Id)).ToArray());
    public Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken cancellationToken) =>
        Task.FromResult((catalogId == CatalogId ? Items : Sources.GetValueOrDefault(catalogId) ?? []).Any(item => item.Id == itemId && item.IsActive));
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListAllItemsAsync(Guid id, CancellationToken ct)
    {
        FullItemReads++;
        return Task.FromResult(id == CatalogId ? Items : Sources.GetValueOrDefault(id) ?? []);
    }
    public Task<FormCatalogMaximumOfferRow> FindMaximumOfferSizeAsync(Guid catalogId, string? fixedContainmentJson, IReadOnlyCollection<Guid> personFieldIds, CancellationToken ct,
        Guid? groupByFieldId = null)
    {
        MaximumReads.Add((fixedContainmentJson, personFieldIds.Order().ToArray(), groupByFieldId));
        return Task.FromResult(Maximum);
    }
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListOfferItemsAsync(Guid id, CancellationToken ct, string? fieldValueContainmentJson = null, int limit = 201) => throw new NotSupportedException();
    public Task<FormCatalogsPageResponse> FindPageAsync(ListFormCatalogsRequest request, bool canEdit, bool canReadForms, CancellationToken ct, bool canReadRecords = false, bool canReadPersonAttributes = false) => throw new NotSupportedException();
    public Task<int> CountUsageAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
        CancellationToken cancellationToken)
    {
        SummaryReads++;
        var presentation = FormCatalogFieldReader.RequestedPresentation(request);
        var items = catalogId == CatalogId ? Items : Sources.GetValueOrDefault(catalogId) ?? [];
        var choices = Sources.Values.SelectMany(options => options).ToDictionary(item => item.Id, item => item.ToLabel());
        var cultures = request.Cultures.Select(language => language.Culture).ToArray();
        var check = FormCatalogFieldPresentation.Check(presentation, Fields, items, choices, "Text", cultures);
        var invalid = cultures.Where(culture => items.Where(item => item.IsActive)
            .Select(item => FormCatalogPresentationPolicy.Compose(presentation, FormCatalogFieldPresentation.Values(item, Fields, choices, culture, "Text")))
            .Any(shown => shown.Title.Length <= BusinessFormCatalogItem.MaxTextLength && !FormCatalogPresentationPolicy.IsValid(shown))).ToArray();
        return Task.FromResult(new FormCatalogDetailSummaryRow(new Dictionary<Guid, int>(), check)
        {
            InvalidPresentationCultures = invalid,
        });
    }
    public Task<PagedResult<FormRuleConditionChoiceResponse>> ListConditionChoicesAsync(Guid catalogId, ListFormCatalogItemsRequest request,
        CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<long?> FindItemsRevisionAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<PagedResult<FormCatalogItemResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogFieldUsageRow>> ListFieldUsageAsync(Guid catalogId, IReadOnlyCollection<Guid> fieldIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<FormCatalogFieldUsageRow>>([]);
    public Task<bool> ExistsSourceUsageAsync(Guid catalogId, CancellationToken ct) => Task.FromResult(false);
    public Task<IReadOnlyList<FormCatalogItemUsageRow>> ListItemUsesAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<FormCatalogUsageRow>>([]);
}
