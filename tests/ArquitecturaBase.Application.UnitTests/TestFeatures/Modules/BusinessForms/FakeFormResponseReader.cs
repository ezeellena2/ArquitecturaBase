using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
internal sealed class FakeFormResponseReader : IFormResponseReader
{
    private const string SubmitLabel = "{\"es\":\"Enviar\",\"en\":\"Submit\"}";
    public IReadOnlyList<FormRecordChainStoredRow> Chain { get; set; } = [];
    public IReadOnlyList<Guid> AncestorDefinitionIds { get; set; } = [];
    public Action? BeforeChainReturn { get; set; }
    public int ChainReads { get; private set; }
    public Task<IReadOnlyList<FormRecordChainStoredRow>> ListChainAsync(Guid recordId, CancellationToken ct) { ChainReads++; BeforeChainReturn?.Invoke(); return Task.FromResult(Chain); }
    public Task<IReadOnlyList<Guid>> ListAncestorDefinitionIdsAsync(Guid recordId, CancellationToken ct) => Task.FromResult(AncestorDefinitionIds);
    public FormRecordNavigationRow? RecordNavigation { get; set; }
    public int NavigationReads { get; private set; }
    public ListFormRecordsRequest? NavigationRequest { get; private set; }
    public Task<FormRecordNavigationRow?> FindRecordNavigationAsync(FormResponseDefinitionRow definition, Guid recordId, ListFormRecordsRequest request, CancellationToken cancellationToken)
    {
        Reads++; NavigationReads++; NavigationRequest = request; BeforeReturn?.Invoke();
        return Task.FromResult(RecordNavigation?.RecordId == recordId ? RecordNavigation : null);
    }
    public int Reads { get; private set; }
    public Action? BeforeReturn { get; set; }
    public Action? BeforeDefinitionReturn { get; set; }
    public FormResponseDefinitionRow? Definition { get; set; }
    public int DefinitionReads { get; private set; }
    public int ExportSnapshotReads { get; private set; }
    public List<int> ExportBatchSizes { get; } = [];
    public IReadOnlyList<FormResponseStoredRow> ExportRows { get; set; } = [];
    public IReadOnlyList<FormRecordResultRow> DetailResults { get; set; } = [];
    public void ArrangeExport(int count)
    {
        var version = new FormResponseVersionRow(Guid.NewGuid(), 1, "{\"es\":\"Formulario\",\"en\":\"Form\"}", "{\"format\":1,\"questions\":[]}", "es", ["es", "en"]);
        Definition = new(Guid.NewGuid(), "T", version.Id, [version]);
        ExportRows = Enumerable.Range(1, count).Select(number => new FormResponseStoredRow(
            new(Guid.NewGuid(), Guid.NewGuid(), number, Definition.Id, "T", version.Id, 1, version.NameJson, version.SchemaJson, "[]"),
            new DateTime(2026, 10, 16, 12, 0, 0, DateTimeKind.Utc), new(Guid.NewGuid(), "Employee")) { Version = version }).ToArray();
    }
    public Task<IReadOnlyList<Guid>> ListExportIdsAsync(FormResponseDefinitionRow definition, ListFormRecordsRequest request, int limit, CancellationToken cancellationToken)
    {
        ExportSnapshotReads++;
        return Task.FromResult<IReadOnlyList<Guid>>(ExportRows.Where(row => request.UpToNumber is null || row.Record.Number <= request.UpToNumber).Take(limit).Select(row => row.Record.SourceReceiptId).ToArray());
    }
    public Task<IReadOnlyList<FormResponseStoredRow>> ListExportBatchAsync(FormResponseDefinitionRow definition, IReadOnlyCollection<Guid> ids,
        IReadOnlyCollection<Guid> attachmentFields, CancellationToken cancellationToken)
    {
        ExportBatchSizes.Add(ids.Count);
        return Task.FromResult<IReadOnlyList<FormResponseStoredRow>>(ExportRows.Where(row => ids.Contains(row.Record.SourceReceiptId)).ToArray());
    }
    public Task<FormResponseDefinitionRow?> FindDefinitionAsync(Guid id, CancellationToken cancellationToken) { Reads++; DefinitionReads++; var snapshot = Definition; BeforeDefinitionReturn?.Invoke(); return Task.FromResult(snapshot); }
    public ListFormRecordsRequest? ListRequest { get; private set; }
    public Task<PagedResult<FormResponseStoredRow>> ListAsync(FormResponseDefinitionRow definition, ListFormRecordsRequest request, CancellationToken cancellationToken)
    {
        Reads++; ListRequest = request; BeforeReturn?.Invoke();
        return Task.FromResult(new PagedResult<FormResponseStoredRow>(ExportRows, request.Page, request.PageSize, ExportRows.Count));
    }
    public FormRecordFacetRequest? FacetRequest { get; private set; }
    public Task<PagedResult<FormResponseFacetOptionResponse>> ListFacetsAsync(FormResponseDefinitionRow definition, FormRecordFacetRequest request, CancellationToken cancellationToken)
    {
        Reads++; FacetRequest = request; BeforeReturn?.Invoke();
        return Task.FromResult(new PagedResult<FormResponseFacetOptionResponse>([new("private", "Private", ExportRows.Count)], request.Page, request.PageSize, 1));
    }
    public Task<PagedResult<FormResponseFacetLabelResponse>> ListFacetOptionsAsync(FormResponseDefinitionRow definition, FormRecordFacetRequest request, CancellationToken cancellationToken)
    {
        Reads++; FacetRequest = request; BeforeReturn?.Invoke();
        return Task.FromResult(new PagedResult<FormResponseFacetLabelResponse>([new("private", "Private")], request.Page, request.PageSize, 1));
    }
    /// <summary>Responses that belong to someone without being among the rows, like the ones of a workflow, a file or a PDF.</summary>
    public HashSet<(Guid RecordId, Guid ActorUserId)> Owned { get; } = [];
    public int OwnershipReads { get; private set; }
    public Task<bool> ExistsByActorAsync(Guid recordId, Guid actorUserId, CancellationToken cancellationToken)
    {
        OwnershipReads++;
        return Task.FromResult(Owned.Contains((recordId, actorUserId))
            || ExportRows.Any(row => row.Record.RecordId == recordId && row.Actor.UserId == actorUserId));
    }
    public int? UnresolvedActionCount { get; set; }
    public Task<int?> CountUnresolvedActionsAsync(FormResponseDefinitionRow definition, CancellationToken cancellationToken) => Task.FromResult(UnresolvedActionCount);
    public FormResponseAmendmentRow Amendment { get; set; } = new(null, null, null);
    public int AmendmentReads { get; private set; }
    public Task<FormResponseAmendmentRow> FindAmendmentAsync(Guid recordId, CancellationToken cancellationToken)
    {
        AmendmentReads++;
        return Task.FromResult(Amendment);
    }
    public async Task<FormResponseDetailRow?> FindDetailAsync(Guid id, Guid readerUserId, Guid? ownerUserId, CancellationToken cancellationToken)
    {
        var row = await FindRecordAsync(id, cancellationToken);
        if (row is null || ownerUserId is not null && row.Actor.UserId != ownerUserId) return null;
        var record = row.Record;
        var version = new FormEntryVersionRow(record.VersionId, record.VersionNumber, record.NameJson, SubmitLabel,
            row.Version!.OriginalCulture, record.SchemaJson);
        var definition = new FormEntryDefinitionRow(record.DefinitionId, record.Prefix, Definition?.ActiveVersionId, false, version)
            { OriginalCulture = version.Culture };
        return new(row, DetailResults.Where(result => result.RecordId == id).ToArray(), EnteredInApp: false, HasSuggestionChain: Chain.Count > 1,
            ReaderIsActive: false, EntryContext: new(definition, CurrentRulesJson: null, CurrentPdfDesignJson: null));
    }
    public Task<FormResponseStoredRow?> FindRecordAsync(Guid id, CancellationToken cancellationToken)
    {
        Reads++; BeforeReturn?.Invoke();
        return Task.FromResult(ExportRows.SingleOrDefault(row => row.Record.RecordId == id));
    }
    public Task<long?> FindLatestNumberAsync(Guid id, CancellationToken cancellationToken) => Task.FromResult<long?>(Definition is null ? null : ExportRows.Select(row => row.Record.Number).DefaultIfEmpty(0).Max());
}
