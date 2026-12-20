using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

public interface IFormCatalogReader
{
    Task<IReadOnlyList<FormCatalogStoredItemRow>> ListAllItemsAsync(Guid catalogId, CancellationToken cancellationToken);
    /// <summary>Only the requested items belonging to one of the source catalogs, including historical inactive items.</summary>
    Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken);
    /// <summary>The translated labels of the chosen items, including inactive items from their original source.</summary>
    Task<IReadOnlyList<FormCatalogItemLabelRow>> ListItemLabelsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken);
    Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken cancellationToken);
    /// <summary>The active options within the containment, in order, up to <paramref name="limit"/> (one more than a list takes, to tell it passed).</summary>
    Task<IReadOnlyList<FormCatalogStoredItemRow>> ListOfferItemsAsync(Guid catalogId, CancellationToken cancellationToken,
        string? fieldValueContainmentJson = null, int limit = 201);
    Task<FormCatalogsPageResponse> FindPageAsync(ListFormCatalogsRequest request, bool canEdit, bool canReadForms,
        CancellationToken cancellationToken, bool canReadRecords = false, bool canReadPersonAttributes = false);
    Task<FormCatalogStoredRow?> FindAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>The catalog a field takes its values from, without counting its options or its uses (AB-358).</summary>
    Task<FormCatalogSourceRow?> FindSourceAsync(Guid id, CancellationToken cancellationToken);
    Task<int> CountUsageAsync(Guid catalogId, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormCatalogFieldUsageRow>> ListFieldUsageAsync(Guid catalogId, IReadOnlyCollection<Guid> fieldIds, CancellationToken cancellationToken);
    Task<bool> ExistsSourceUsageAsync(Guid catalogId, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormCatalogItemUsageRow>> ListItemUsesAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken);
    // LD1-A: with the field a question chooses first by, it also counts the values and the options of the largest one.
    Task<FormCatalogMaximumOfferRow> FindMaximumOfferSizeAsync(Guid catalogId, string? fixedContainmentJson, IReadOnlyCollection<Guid> personFieldIds,
        CancellationToken cancellationToken, Guid? groupByFieldId = null);
    Task<int> CountActiveItemsAsync(Guid catalogId, CancellationToken cancellationToken);
    Task<long?> FindItemsRevisionAsync(Guid id, CancellationToken cancellationToken);
    Task<PagedResult<FormCatalogItemResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken cancellationToken);
    Task<PagedResult<FormRuleConditionChoiceResponse>> ListConditionChoicesAsync(Guid catalogId, ListFormCatalogItemsRequest request,
        CancellationToken cancellationToken);
    Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
        CancellationToken cancellationToken);
}
