using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
namespace ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
public interface IFormResponseReader
{
    Task<FormRecordNavigationRow?> FindRecordNavigationAsync(FormResponseDefinitionRow definition, Guid recordId, ListFormRecordsRequest request, CancellationToken cancellationToken);
    Task<FormResponseDefinitionRow?> FindDefinitionAsync(Guid id, CancellationToken cancellationToken);
    /// <summary>F2: the form's current, not voided responses with actions to resolve; null while no response of the form ran an action.</summary>
    Task<int?> CountUnresolvedActionsAsync(FormResponseDefinitionRow definition, CancellationToken cancellationToken);
    Task<PagedResult<FormResponseStoredRow>> ListAsync(FormResponseDefinitionRow definition, ListFormRecordsRequest request, CancellationToken cancellationToken);
    Task<PagedResult<FormResponseFacetOptionResponse>> ListFacetsAsync(FormResponseDefinitionRow definition, FormRecordFacetRequest request, CancellationToken cancellationToken);
    Task<PagedResult<FormResponseFacetLabelResponse>> ListFacetOptionsAsync(FormResponseDefinitionRow definition, FormRecordFacetRequest request, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormRecordChainStoredRow>> ListChainAsync(Guid recordId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ListAncestorDefinitionIdsAsync(Guid recordId, CancellationToken cancellationToken);
    Task<FormResponseStoredRow?> FindRecordAsync(Guid id, CancellationToken cancellationToken);
    Task<FormResponseDetailRow?> FindDetailAsync(Guid id, Guid readerUserId, Guid? ownerUserId, CancellationToken cancellationToken);
    /// <summary>Who corrected or voided a response, when it was replaced and how the version it replaced ended, for its detail.</summary>
    Task<FormResponseAmendmentRow> FindAmendmentAsync(Guid recordId, CancellationToken cancellationToken);
    Task<bool> ExistsByActorAsync(Guid recordId, Guid actorUserId, CancellationToken cancellationToken);
    Task<IReadOnlyList<Guid>> ListExportIdsAsync(FormResponseDefinitionRow definition, ListFormRecordsRequest request, int limit, CancellationToken cancellationToken);
    Task<IReadOnlyList<FormResponseStoredRow>> ListExportBatchAsync(FormResponseDefinitionRow definition, IReadOnlyCollection<Guid> ids,
        IReadOnlyCollection<Guid> attachmentFields, CancellationToken cancellationToken);
    Task<long?> FindLatestNumberAsync(Guid id, CancellationToken cancellationToken);
}
