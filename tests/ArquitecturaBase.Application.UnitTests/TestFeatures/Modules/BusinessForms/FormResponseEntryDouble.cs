using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

/// <summary>
/// What the detail of a response describes with the app's form (VF1-A), over the responses of a <see cref="FakeFormResponseReader"/>:
/// the version of each one, published, without rules, issuers or person data and with catalogs that are no longer there.
/// </summary>
internal sealed class FormResponseEntryDouble : IFormEntryReader, IFormEntryManualCatalogReader
{
    private const string SubmitLabel = "{\"es\":\"Enviar\",\"en\":\"Submit\"}";
    private readonly FakeFormResponseReader responses;
    private readonly FormResponseEntryCatalogPolicy catalogs;
    private readonly FormEntryVersionPolicy describer;

    public FormResponseEntryDouble(FakeFormResponseReader responses)
    {
        this.responses = responses;
        var sources = new FormCatalogPreparationFixture { CatalogMissing = true };
        var options = new FormCatalogOptionsPolicy(sources, sources, new FormCatalogPersonReader());
        var entryCatalogs = new FormEntryCatalogPolicy(options, this, sources);
        catalogs = new(entryCatalogs, options, this);
        describer = new(this, entryCatalogs, new(sources.Rules, sources), new FakeFormSettingsReader(), new([], sources.Rules));
    }

    /// <summary>The detail's form over these responses, with whether the person reading may correct them.</summary>
    public FormResponseEntryPolicy Policy(FormRecordAmendmentGuard amendments) => new(this, describer, catalogs, amendments);

    public Task<FormEntryManualCatalogBatchRow> FindAsync(IReadOnlyList<FormEntryManualOptionProbe> probes,
        IReadOnlyList<FormEntrySavedGroupProbe> saved, CancellationToken cancellationToken) =>
        Task.FromResult(new FormEntryManualCatalogBatchRow([], []));

    public Task<FormEntryDefinitionRow?> FindDefinitionAsync(Guid definitionId, Guid? versionId, CancellationToken cancellationToken)
    {
        var row = responses.ExportRows.FirstOrDefault(value => value.Record.DefinitionId == definitionId && value.Record.VersionId == versionId);
        return Task.FromResult(row is null ? null : new FormEntryDefinitionRow(definitionId, row.Record.Prefix, versionId, false,
            new(row.Record.VersionId, row.Record.VersionNumber, row.Record.NameJson, SubmitLabel, row.Version!.OriginalCulture, row.Record.SchemaJson)));
    }

    public Task<IReadOnlyList<FormCatalogSourceRow>> ListCatalogSourcesAsync(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<FormCatalogSourceRow>>([]);

    public Task<IReadOnlyList<FormEntryRecipientFilterRow>> ListRecipientFilterValuesAsync(Guid userId, IReadOnlyCollection<Guid> attributeIds,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<PagedResult<FormCatalogStoredItemRow>> ListItemsAsync(FormEntryItemsQuery query, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListSavedCatalogOptionsAsync(Guid catalogId, IReadOnlyCollection<Guid> ids,
        CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormEntryGroupRow>> ListGroupsAsync(Guid catalogId, string? containment, Guid fieldId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<PagedResult<FormCatalogFilterOptionResponse>> ListPeopleAsync(Guid recipientUserId, FormCatalogFilterDefinition filters,
        FormEntryItemsQuery query, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<FormEntryOutcomeRow?> FindOutcomeAsync(Guid recordId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormEntryOriginRow>> ListOriginsAsync(IReadOnlyCollection<Guid> sourceReceiptIds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
}
