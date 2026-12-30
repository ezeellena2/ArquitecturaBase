using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using Microsoft.Extensions.Time.Testing;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;

internal sealed class FormCatalogProposalFixture : IFormCatalogRepository, IFormCatalogFilterReader, IFormCatalogReader
{
    public CatalogAssistantFixture Assistant { get; } = new();
    public FakeUnitOfWork Uow { get; } = new();
    public FakeCurrentUser Current { get; } = new();
    public FakeTimeProvider Time { get; } = new(new DateTimeOffset(2026, 10, 17, 18, 0, 0, TimeSpan.Zero));
    public List<BusinessFormCatalog> Catalogs { get; } = [];
    public List<Guid> Locks { get; } = [];
    public Action? WhileLocking { get; set; }
    public int PreviewReads { get; private set; }
    public bool SampleExists { get; set; } = true;
    public FormCatalogFilterPreviewResponse Preview { get; set; } = new([new(Guid.NewGuid(), "Fictitious supervisor", "Supervisores")], 1, false);
    public IReadOnlyList<FormCatalogFilterChoiceResponse> Roles { get; set; } = [new(CatalogAssistantFixture.RoleId.ToString(), "Supervisores")];
    public FormCatalogProposalService Service { get; }
    public FormCatalogProposalFixture()
    {
        Current.UserId = Assistant.Actor;
        Service = new(this, this, Assistant.Users, Assistant.Permissions, Current, Uow, Time, this);
    }
    public StructuredCatalogProposalAcceptanceRequest Request(string culture = "es") => new(
        Assistant.Context with { ChannelId = "whatsapp-assistant", SubjectUserId = Assistant.Actor, Culture = culture },
        new(Assistant.TurnId, Guid.NewGuid(), new("forms.catalog-filters.propose", 1), CatalogAssistantFixture.Proposal, AssistantCapabilityRole.Authoring)
        { ObservedReads = [Assistant.Observed()] },
        new("fictitious-profile", 3, "fictitious-instructions", 7, Time.GetUtcNow().UtcDateTime.AddMinutes(-2), "whatsapp-assistant"));
    public BusinessFormCatalog Pending(string culture = "es")
    {
        var request = Request(culture);
        var payload = (FormCatalogProposalPayload)request.Proposal.Payload;
        var evidence = new FormCatalogProposalEvidence(culture, Assistant.Actor, request.Provenance.OccurredAtUtc,
            request.Proposal.TurnId, request.Proposal.Capability.Id, request.Proposal.Capability.Version, request.Provenance, payload, 1);
        var catalog = BusinessFormCatalog.CreateProposedFilters(culture, new Dictionary<string,string> { [culture] = payload.Name },
            new Dictionary<string,string> { [culture] = payload.Description }, JsonSerializer.Serialize(payload.Filters, JsonSerializerOptions.Web),
            request.Proposal.Id, JsonSerializer.Serialize(evidence, JsonSerializerOptions.Web));
        Catalogs.Add(catalog);
        return catalog;
    }
    public ApproveFormCatalogProposalRequest Approval(BusinessFormCatalog catalog, string culture = "es") => new(catalog.Revision,
        new Dictionary<string,string?> { [culture] = "Reviewed supervisors" },
        new Dictionary<string,string?> { [culture] = "Reviewed active supervisors" }, CatalogAssistantFixture.Proposal.Filters, Assistant.Actor);
    public Task LockKeyAsync(string key, CancellationToken cancellationToken) => Task.CompletedTask;
    public Task LockFoldersAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task<Guid?> FindIdByKeyAsync(string key, CancellationToken cancellationToken) => Task.FromResult<Guid?>(null);
    public Task LockAsync(Guid id, CancellationToken ct)
    {
        TransactionGuard.Require(() => Uow.InTransaction);
        Locks.Add(id); WhileLocking?.Invoke(); WhileLocking = null;
        return Task.CompletedTask;
    }
    public Task<BusinessFormCatalog?> GetAsync(Guid id, CancellationToken ct) => Task.FromResult(Catalogs.SingleOrDefault(catalog => catalog.Id == id));
    public Task<BusinessFormCatalog?> GetForDeletionAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<BusinessFormCatalog?> GetByCreationRequestAsync(Guid actorId, Guid requestId, CancellationToken ct) => Task.FromResult<BusinessFormCatalog?>(null);
    public Task<BusinessFormCatalog?> GetByProposalAsync(Guid id, CancellationToken ct) => Task.FromResult(Catalogs.SingleOrDefault(catalog => catalog.ProposalId == id));
    public Task<List<BusinessFormCatalogItem>> ListItemsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<List<BusinessFormCatalogItem>> ListItemsByIdAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct) =>
        Task.FromResult(new List<BusinessFormCatalogItem>());
    public Task<List<BusinessFormCatalogItem>> ListActiveItemsHoldingAsync(Guid catalogId, IReadOnlyCollection<string> containmentJsons,
        IReadOnlyCollection<Guid> exceptItemIds, CancellationToken ct) => Task.FromResult(new List<BusinessFormCatalogItem>());
    public Task<FormCatalogItemFactsRow> FindItemFactsAsync(Guid catalogId, IReadOnlyCollection<string> codes, IReadOnlyCollection<Guid> exceptItemIds,
        CancellationToken ct) => Task.FromResult(new FormCatalogItemFactsRow(0, 0, []));
    public void Add(BusinessFormCatalog catalog) { TransactionGuard.Require(() => Uow.InTransaction); Catalogs.Add(catalog); }
    public void Remove(BusinessFormCatalog catalog) => throw new NotSupportedException();
    public Task RemoveDependentsAsync(Guid catalogId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public void AddItems(IEnumerable<BusinessFormCatalogItem> items) => throw new NotSupportedException();
    public void RemoveItems(IEnumerable<BusinessFormCatalogItem> items) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogFilterChoiceResponse>> ListRolesAsync(CancellationToken ct) => Task.FromResult(Roles);
    public Task<PagedResult<FormCatalogFilterSampleUserResponse>> ListSampleUsersAsync(FormCatalogFilterOptionsRequest request, CancellationToken ct) => throw new NotSupportedException();
    public Task<bool> ExistsActiveSampleUserAsync(Guid id, CancellationToken ct) => Task.FromResult(SampleExists);
    public Task<FormCatalogFilterPreviewResponse> FindPreviewAsync(Guid sample, FormCatalogFilterDefinition filters, CancellationToken ct)
    { PreviewReads++; return Task.FromResult(Preview); }
    public async Task<FormCatalogSourceRow?> FindSourceAsync(Guid id, CancellationToken ct) =>
        await FindAsync(id, ct) is { } row ? FormCatalogSourceRow.From(row) : null;
    public Task<FormCatalogStoredRow?> FindAsync(Guid id, CancellationToken ct)
    {
        var catalog = Catalogs.SingleOrDefault(value => value.Id == id);
        return Task.FromResult(catalog is null ? null : new FormCatalogStoredRow(catalog.Id, catalog.Key, catalog.NameJson,
            catalog.DescriptionJson, catalog.OriginalCulture, catalog.Kind.ToString(), catalog.Revision, catalog.IsActive, catalog.CreatedAtUtc,
            catalog.CreatedBy, catalog.ModifiedAtUtc, catalog.ModifiedBy, 0, catalog.FiltersJson, catalog.ProposalEvidenceJson,
            catalog.ProposalState, catalog.ProposalDecidedByUserId, catalog.ProposalDecidedAtUtc));
    }
    public Task<int> CountActiveItemsAsync(Guid catalogId, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<int> CountUsageAsync(Guid id, CancellationToken ct) => Task.FromResult(0);
    public async Task<IReadOnlyList<FormCatalogItemLabelRow>> ListItemLabelsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        (await ListItemsByIdsAsync(itemIds, catalogIds, cancellationToken)).Select(item => item.ToLabel()).ToArray();

    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds,
        IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken cancellationToken) =>
        throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListAllItemsAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListOfferItemsAsync(Guid id, CancellationToken ct, string? fieldValueContainmentJson = null, int limit = 201) => throw new NotSupportedException();
    public Task<FormCatalogsPageResponse> FindPageAsync(ListFormCatalogsRequest request, bool edit, bool read, CancellationToken ct, bool canReadRecords = false, bool canReadPersonAttributes = false) => throw new NotSupportedException();
    public Task<long?> FindItemsRevisionAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
    public Task<PagedResult<FormCatalogItemResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken ct) => throw new NotSupportedException();
    public Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
        CancellationToken cancellationToken) => Task.FromResult(new FormCatalogDetailSummaryRow(new Dictionary<Guid, int>(),
            new(request.Cultures.Select(language => new FormCatalogPresentationCultureCheckResponse(language.Culture, 0, [], 0, [])).ToArray())));
    public Task<PagedResult<FormRuleConditionChoiceResponse>> ListConditionChoicesAsync(Guid catalogId, ListFormCatalogItemsRequest request,
        CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<IReadOnlyList<FormCatalogFieldUsageRow>> ListFieldUsageAsync(Guid catalogId, IReadOnlyCollection<Guid> fieldIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<FormCatalogFieldUsageRow>>([]);
    public Task<bool> ExistsSourceUsageAsync(Guid catalogId, CancellationToken ct) => Task.FromResult(false);
    public Task<IReadOnlyList<FormCatalogItemUsageRow>> ListItemUsesAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken ct) => throw new NotSupportedException();
    public Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken ct) => Task.FromResult<IReadOnlyList<FormCatalogUsageRow>>([]);
    public Task<FormCatalogMaximumOfferRow> FindMaximumOfferSizeAsync(Guid catalogId, string? fixedContainmentJson,
        IReadOnlyCollection<Guid> personFieldIds, CancellationToken cancellationToken, Guid? groupByFieldId = null) => throw new NotSupportedException();
}
