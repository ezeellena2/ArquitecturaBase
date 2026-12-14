using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;

/// <summary>Reads to load a response in the app: the version, the options a person can choose and the saved outcome.</summary>
public interface IFormEntryReader
{
    /// <summary>A form that is not deleted, with the requested published version or, without one, the active one; null if the form does not exist.</summary>
    Task<FormEntryDefinitionRow?> FindDefinitionAsync(Guid definitionId, Guid? versionId, CancellationToken cancellationToken);

    /// <summary>The version of a form that is loaded conversing now (AB-338): its active one with that mode; null when none is.</summary>
    Task<FormEntryVersionRow?> FindConversationVersionAsync(Guid definitionId, CancellationToken cancellationToken);

    /// <summary>The metadata of the named catalogs, including inactive catalogs used in historical response groups.</summary>
    Task<IReadOnlyList<FormCatalogSourceRow>> ListCatalogSourcesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The named attributes, the person's value for each and whether an option belongs to its current source.</summary>
    Task<IReadOnlyList<FormEntryRecipientFilterRow>> ListRecipientFilterValuesAsync(Guid userId, IReadOnlyCollection<Guid> attributeIds,
        CancellationToken cancellationToken);

    /// <summary>Active options of a Manual catalog that pass the containment, searched by texts, details and code, in their order.</summary>
    Task<PagedResult<FormCatalogStoredItemRow>> ListItemsAsync(FormEntryItemsQuery query, CancellationToken cancellationToken);

    /// <summary>The named saved options, including inactive ones, for displaying a response's groups.</summary>
    Task<IReadOnlyList<FormCatalogStoredItemRow>> ListSavedCatalogOptionsAsync(Guid catalogId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken);

    /// <summary>The named saved options of any catalog, including inactive ones, in one read.</summary>
    Task<IReadOnlyList<FormCatalogStoredItemRow>> ListSavedOptionsAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken);

    /// <summary>The state each of those responses has now, by its id, in one read.</summary>
    Task<IReadOnlyDictionary<Guid, string>> ListStatesAsync(IReadOnlyCollection<Guid> recordIds, CancellationToken cancellationToken);

    /// <summary>
    /// The values a field has among the active options of a Manual catalog that pass the containment, as text, with how many
    /// options have each (LD1-A); the options without a value come together, with a null value. Unordered.
    /// </summary>
    Task<IReadOnlyList<FormEntryGroupRow>> ListGroupsAsync(Guid catalogId, string? containment, Guid fieldId, CancellationToken cancellationToken);

    /// <summary>People of a Filters catalog for the person who loads, searched by the shown texts, in the catalog's order.</summary>
    Task<PagedResult<FormCatalogFilterOptionResponse>> ListPeopleAsync(Guid recipientUserId, FormCatalogFilterDefinition filters,
        FormEntryItemsQuery query, CancellationToken cancellationToken);

    /// <summary>When the response was submitted, its state and whether a rule already asked for its approval.</summary>
    Task<FormEntryOutcomeRow?> FindOutcomeAsync(Guid recordId, CancellationToken cancellationToken);

    /// <summary>Who loaded each of those receipts in the app and when; receipts from a channel are not returned.</summary>
    Task<IReadOnlyList<FormEntryOriginRow>> ListOriginsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken);
}
