using System.Globalization;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Validation;
using ArquitecturaBase.Application.UnitTests.TestDoubles;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Auth;
using ArquitecturaBase.Application.UnitTests.TestDoubles.Users;
using ArquitecturaBase.Application.UnitTests.TestFeatures.Modules.BusinessForms;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.UnitTests.Modules.BusinessForms;

public sealed class FormCatalogDeletionTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_unused_manual_catalog_is_deleted_with_its_options_and_folders_under_the_capture_lock_order()
    {
        var (catalog, items) = ManualCatalog("C1", "C2", "C3");
        var repository = new FormCatalogCapacityRepository(catalog, items);
        repository.CatalogsWithFolders.Add(catalog.Id);
        var reader = new FormCatalogFieldReader();
        var work = new FakeUnitOfWork();

        var result = await CreateService(repository, reader, work).DeleteAsync(catalog.Id, new(1), Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal(["catalog:" + catalog.Id.ToString("N"), "folders"], repository.LockSteps);
        Assert.Null(repository.Catalog);
        Assert.Empty(repository.Items);
        Assert.DoesNotContain(catalog.Id, repository.CatalogsWithFolders);
        Assert.Equal([catalog.Id], reader.CatalogUseReads.Single());
        Assert.Equal(1, work.Commits);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_unused_filters_or_approved_proposal_catalog_reports_deletable_and_is_deleted(bool approvedProposal)
    {
        BusinessFormCatalog catalog;
        if (approvedProposal)
        {
            catalog = BusinessFormCatalog.CreateProposedManual("es", Names("Clientes"), Names(), BusinessFormCatalogValueType.Text,
                Guid.CreateVersion7(), SampleEvidenceJson());
            Assert.True(catalog.ApproveManualProposal(1, Guid.NewGuid(), DateTime.UnixEpoch).IsSuccess);
        }
        else
        {
            catalog = BusinessFormCatalog.CreateFilters("es", Names("Supervisores"), Names(), """{"textColumn":"name","detailColumn":null,"conditions":[],"excludeRecipient":false,"sortColumn":"name","sortDescending":false}""");
        }
        var repository = new FormCatalogCapacityRepository(catalog);
        var reader = new FormCatalogFieldReader();
        reader.Catalogs[catalog.Id] = StoredRow(catalog, 0);
        var work = new FakeUnitOfWork();
        var service = CreateService(repository, reader, work);

        var detail = await service.GetAsync(catalog.Id, Ct);
        Assert.True(detail.IsSuccess);
        Assert.NotNull(detail.Value.Deletion);
        Assert.True(detail.Value.Deletion.CanDelete);
        Assert.Equal(catalog.Revision, detail.Value.Deletion.Revision);
        Assert.Equal(approvedProposal ? 0 : null, detail.Value.Deletion.ItemsCount);
        Assert.Empty(detail.Value.Deletion.Uses);

        var deleted = await service.DeleteAsync(catalog.Id, new(catalog.Revision), Ct);
        Assert.True(deleted.IsSuccess);
        Assert.Null(repository.Catalog);
        Assert.Equal(1, work.Commits);
    }

    [Fact]
    public async Task A_catalog_in_use_is_not_deleted_and_returns_conflict_with_its_uses()
    {
        using var culture = WithCulture("es");
        var (catalog, items) = ManualCatalog("C1", "C2");
        var repository = new FormCatalogCapacityRepository(catalog, items);
        repository.CatalogsWithFolders.Add(catalog.Id);
        var reader = new FormCatalogFieldReader();
        reader.CatalogUses.Add(new(catalog.Id, "forms", """{"es":"Visita a clientes","en":"Customer visit"}""", 1, 2, 14));
        reader.CatalogUses.Add(new(catalog.Id, "records", """{"es":"Visita a clientes","en":"Customer visit"}""", 14));
        var work = new FakeUnitOfWork();

        var result = await CreateService(repository, reader, work, BusinessFormsPermissions.Read, BusinessFormsPermissions.RecordsRead)
            .DeleteAsync(catalog.Id, new(1), Ct);

        Assert.True(result.IsFailure);
        Assert.Equal(FormCatalogErrors.InUse.Code, result.Error.Code);
        Assert.Equal(ErrorType.Conflict, result.Error.Type);
        var uses = Assert.IsAssignableFrom<IReadOnlyList<FormCatalogDeletionUseResponse>>(result.Error.Metadata!["uses"]);
        Assert.Collection(uses,
            first =>
            {
                Assert.Equal("forms", first.Kind);
                Assert.Equal("Visita a clientes", first.Name);
                Assert.Equal(1, first.Count);
                Assert.Equal(2, first.VersionCount);
                Assert.Equal(14, first.ResponseCount);
            },
            second =>
            {
                Assert.Equal("records", second.Kind);
                Assert.Equal("Visita a clientes", second.Name);
                Assert.Equal(14, second.Count);
            });
        Assert.NotNull(repository.Catalog);
        Assert.Equal(2, repository.Items.Count);
        Assert.Contains(catalog.Id, repository.CatalogsWithFolders);
        Assert.Equal(0, work.Commits);
    }

    [Fact]
    public async Task Detail_and_conflict_respect_form_record_and_person_attribute_permissions()
    {
        using var culture = WithCulture("es");
        var (catalog, items) = ManualCatalog("C1");
        var repository = new FormCatalogCapacityRepository(catalog, items);
        var reader = new FormCatalogFieldReader();
        reader.Catalogs[catalog.Id] = StoredRow(catalog, items.Length);
        reader.CatalogUses.AddRange([
            new(catalog.Id, "forms", """{"es":"Visita a clientes","en":"Customer visit"}""", 2, 2, 14),
            new(catalog.Id, "records", """{"es":"Visita a clientes","en":"Customer visit"}""", 14),
            new(catalog.Id, "rules", """{"es":"Visita a clientes","en":"Customer visit"}""", 1),
            new(catalog.Id, "suggestions", """{"es":"Visita a clientes","en":"Customer visit"}""", 1),
            new(catalog.Id, "catalogs", """{"es":"Sucursales","en":"Branches"}""", 1),
            new(catalog.Id, "people", """{"es":"Zona","en":"Zone"}""", 1),
        ]);

        var catalogOnly = CreateService(repository, reader, new FakeUnitOfWork());
        var hiddenDetail = await catalogOnly.GetAsync(catalog.Id, Ct);
        Assert.True(hiddenDetail.IsSuccess);
        Assert.False(hiddenDetail.Value.Deletion!.CanDelete);
        Assert.Equal(1, hiddenDetail.Value.Deletion.ItemsCount);
        Assert.Collection(hiddenDetail.Value.Deletion.Uses,
            forms => { Assert.Equal("forms", forms.Kind); Assert.Null(forms.Name); Assert.Equal(2, forms.Count); Assert.Null(forms.VersionCount); Assert.Null(forms.ResponseCount); },
            records => { Assert.Equal("records", records.Kind); Assert.Null(records.Name); Assert.Equal(1, records.Count); },
            rules => { Assert.Equal("rules", rules.Kind); Assert.Null(rules.Name); Assert.Equal(1, rules.Count); },
            suggestions => { Assert.Equal("suggestions", suggestions.Kind); Assert.Null(suggestions.Name); Assert.Equal(1, suggestions.Count); },
            catalogs => { Assert.Equal("catalogs", catalogs.Kind); Assert.Equal("Sucursales", catalogs.Name); Assert.Equal(1, catalogs.Count); },
            people => { Assert.Equal("people", people.Kind); Assert.Null(people.Name); Assert.Equal(1, people.Count); });

        var formsWithoutRecords = CreateService(repository, reader, new FakeUnitOfWork(), BusinessFormsPermissions.Read);
        var formsDetail = await formsWithoutRecords.GetAsync(catalog.Id, Ct);
        var formsUse = formsDetail.Value.Deletion!.Uses[0];
        Assert.Equal("Visita a clientes", formsUse.Name);
        Assert.Equal(2, formsUse.VersionCount);
        Assert.Null(formsUse.ResponseCount);
        Assert.Equal(1, formsDetail.Value.Deletion.Uses[1].Count);

        var full = CreateService(repository, reader, new FakeUnitOfWork(),
            BusinessFormsPermissions.Read, BusinessFormsPermissions.RecordsRead, BusinessFormsPermissions.PersonDataManage);
        var fullDetail = await full.GetAsync(catalog.Id, Ct);
        Assert.Equal(14, fullDetail.Value.Deletion!.Uses[0].ResponseCount);
        Assert.Equal(14, fullDetail.Value.Deletion.Uses[1].Count);
        Assert.Equal("Zona", fullDetail.Value.Deletion.Uses[5].Name);
    }

    [Fact]
    public async Task List_attaches_deletion_in_one_batch_for_manual_and_filters_rows_and_skips_external()
    {
        using var culture = WithCulture("es");
        var manualId = Guid.CreateVersion7();
        var filtersId = Guid.CreateVersion7();
        var externalId = Guid.CreateVersion7();
        var page = new FormCatalogsPageResponse([
            new(manualId, "Clientes", null, "Manual", 2, 0, "Active", null, true)
            {
                Deletion = new(true, 3, 4, []),
            },
            new(filtersId, "Supervisores", null, "Filters", null, 0, "Active", null, true)
            {
                Deletion = new(true, 1, null, []),
            },
            new(externalId, "Padrón", null, "External", 9, 0, "Active", null, false),
        ], 1, 20, 3, new(new(3, 1, 1) { External = 1 }));
        var reader = new PageCatalogReader(page, [
            new(manualId, "forms", """{"es":"Visita a clientes","en":"Customer visit"}""", 1, 2, 14),
        ]);
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [
            BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage,
            BusinessFormsPermissions.Read, BusinessFormsPermissions.RecordsRead,
        ];
        var service = new FormCatalogService(new FormCatalogCapacityRepository(), reader, new FakeUnitOfWork(),
            RequestValidators.For(new ListFormCatalogsRequestValidator()),
            new(new FakeCurrentUser { UserId = actor }, permissions, new InMemoryUserAccounts { UnknownAccountsAreActive = true }),
            new InMemoryUserAccounts { UnknownAccountsAreActive = true }, new(new FormCatalogCapacityRepository()), new(reader));

        var result = await service.ListAsync(new() { Page = 1, PageSize = 20 }, Ct);

        Assert.True(result.IsSuccess);
        Assert.Equal([manualId, filtersId], reader.RequestedIds.Single());
        var manualDeletion = result.Value.Items[0].Deletion!;
        Assert.False(manualDeletion.CanDelete);
        Assert.Equal(3, manualDeletion.Revision);
        Assert.Equal(4, manualDeletion.ItemsCount);
        Assert.Equal("Visita a clientes", manualDeletion.Uses.Single().Name);
        Assert.True(result.Value.Items[1].Deletion!.CanDelete);
        Assert.Null(result.Value.Items[1].Deletion!.ItemsCount);
        Assert.Null(result.Value.Items[2].Deletion);
    }

    [Fact]
    public async Task External_and_unapproved_proposal_catalogs_cannot_be_deleted_and_omit_deletion_in_detail()
    {
        var external = BusinessFormCatalog.CreateExternal("arca.customers", "es", Names("Clientes ARCA"), Names(), BusinessFormCatalogValueType.Text);
        var pending = BusinessFormCatalog.CreateProposedManual("es", Names("Propuesta"), Names(), BusinessFormCatalogValueType.Text,
            Guid.CreateVersion7(), SampleEvidenceJson());
        var discarded = BusinessFormCatalog.CreateProposedManual("es", Names("Descartada"), Names(), BusinessFormCatalogValueType.Text,
            Guid.CreateVersion7(), SampleEvidenceJson());
        Assert.True(discarded.DiscardProposal(1, Guid.NewGuid(), DateTime.UnixEpoch).IsSuccess);

        foreach (var (catalog, expectedError) in new[]
        {
            (external, FormCatalogErrors.ReadOnly),
            (pending, FormCatalogErrors.RevisionConflict),
            (discarded, FormCatalogErrors.RevisionConflict),
        })
        {
            var repository = new FormCatalogCapacityRepository(catalog);
            var reader = new FormCatalogFieldReader();
            reader.Catalogs[catalog.Id] = StoredRow(catalog, 0);
            var work = new FakeUnitOfWork();
            var service = CreateService(repository, reader, work);

            var detail = await service.GetAsync(catalog.Id, Ct);
            Assert.True(detail.IsSuccess);
            Assert.Null(detail.Value.Deletion);

            var deleted = await service.DeleteAsync(catalog.Id, new(catalog.Revision), Ct);
            Assert.Equal(expectedError, deleted.Error);
            Assert.NotNull(repository.Catalog);
            Assert.Equal(0, work.Commits);
        }
    }

    [Fact]
    public async Task Invalid_or_stale_revision_missing_catalog_or_missing_permission_prevents_deletion()
    {
        var (catalog, items) = ManualCatalog("C1");
        Assert.True(catalog.UpdateManual(1, Names("Clientes"), Names()).IsSuccess);
        var repository = new FormCatalogCapacityRepository(catalog, items);
        var reader = new FormCatalogFieldReader();
        var work = new FakeUnitOfWork();
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage];
        var service = CreateServiceWithPermissions(repository, reader, work, actor, permissions);

        foreach (long? invalid in new long?[] { null, 0, 9007199254740992 })
        {
            var rejected = await service.DeleteAsync(catalog.Id, new(invalid), Ct);
            var validation = Assert.IsType<ValidationError>(rejected.Error);
            Assert.Equal(["expectedRevision"], validation.Errors.Keys);
        }
        Assert.Empty(repository.LockSteps);
        Assert.Equal(0, work.Commits);

        var missing = await service.DeleteAsync(Guid.CreateVersion7(), new(1), Ct);
        Assert.Equal(FormCatalogErrors.NotFound, missing.Error);

        var stale = await service.DeleteAsync(catalog.Id, new(1), Ct);
        Assert.Equal(FormCatalogErrors.RevisionConflict, stale.Error);
        Assert.NotNull(repository.Catalog);

        repository.WhileLocking = () => permissions.Permissions[actor] = [BusinessFormsPermissions.CatalogsRead];
        var revoked = await service.DeleteAsync(catalog.Id, new(2), Ct);
        Assert.Equal(FormDefinitionErrors.Forbidden, revoked.Error);
        Assert.NotNull(repository.Catalog);
        Assert.Single(repository.Items);
    }

    private static (BusinessFormCatalog Catalog, BusinessFormCatalogItem[] Items) ManualCatalog(params string[] codes)
    {
        var catalog = BusinessFormCatalog.CreateManual("es", Names("Clientes"), Names());
        var items = codes.Select((code, index) => catalog.AddManualItem(code, code, null, null, null, index + 1).Value).ToArray();
        return (catalog, items);
    }

    private static Dictionary<string, string> Names(string es = "") => string.IsNullOrEmpty(es) ? [] : new() { ["es"] = es, ["en"] = es };

    private static FormCatalogStoredRow StoredRow(BusinessFormCatalog catalog, int itemsCount) => new(
        catalog.Id, catalog.Key, catalog.NameJson, catalog.DescriptionJson, catalog.OriginalCulture, catalog.Kind.ToString(),
        catalog.Revision, catalog.IsActive, catalog.CreatedAtUtc, catalog.CreatedBy, catalog.ModifiedAtUtc, catalog.ModifiedBy,
        itemsCount, catalog.FiltersJson, catalog.ProposalEvidenceJson, catalog.ProposalState, catalog.ProposalDecidedByUserId,
        catalog.ProposalDecidedAtUtc, catalog.ValueType.ToString(), catalog.LastImportSha256, catalog.LastImportAtUtc,
        catalog.FieldsJson, catalog.PresentationJson, catalog.ProposalId);

    private static string SampleEvidenceJson() =>
        """{"originalCulture":"es","requestedByUserId":"01990000-0000-7000-8000-000000000001","requestedAtUtc":"2026-10-20T10:00:00Z","turnId":"01990000-0000-7000-8000-000000000002","capabilityId":"forms.authoring.propose-catalog","capabilityVersion":2,"provenance":{"modelProfileId":"profile","modelProfileVersion":1,"instructionsId":"inst","instructionsVersion":1,"occurredAtUtc":"2026-10-20T10:00:00Z","channelId":"home"},"previewTotalCount":0,"manual":{"culture":"es","name":"Clientes","description":"","valueType":"text","code":"C1","option":"Uno","fields":[]},"requestedIn":"app"}""";

    private static FormCatalogService CreateService(FormCatalogCapacityRepository repository, FormCatalogFieldReader reader,
        FakeUnitOfWork work, params string[] extraPermissions)
    {
        var actor = Guid.NewGuid();
        var permissions = new FakePermissionService();
        permissions.Permissions[actor] = [BusinessFormsPermissions.CatalogsRead, BusinessFormsPermissions.CatalogsManage, .. extraPermissions];
        return CreateServiceWithPermissions(repository, reader, work, actor, permissions);
    }

    private static FormCatalogService CreateServiceWithPermissions(FormCatalogCapacityRepository repository, FormCatalogFieldReader reader,
        FakeUnitOfWork work, Guid actor, FakePermissionService permissions) =>
        new(repository, reader, work, RequestValidators.For(new UpdateManualCatalogRequestValidator()),
            new(new FakeCurrentUser { UserId = actor }, permissions, new InMemoryUserAccounts { UnknownAccountsAreActive = true }),
            new InMemoryUserAccounts { UnknownAccountsAreActive = true }, new(repository), new(reader));

    private static CultureReset WithCulture(string name)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = new CultureInfo(name);
        return new CultureReset(previous);
    }

    private sealed class CultureReset(CultureInfo previous) : IDisposable
    {
        public void Dispose() => CultureInfo.CurrentUICulture = previous;
    }

    private sealed class PageCatalogReader(FormCatalogsPageResponse page, IReadOnlyList<FormCatalogUsageRow> uses)
        : ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence.IFormCatalogReader
    {
        public List<Guid[]> RequestedIds { get; } = [];
        public Task<FormCatalogsPageResponse> FindPageAsync(ListFormCatalogsRequest request, bool canEdit, bool canReadForms,
            CancellationToken cancellationToken, bool canReadRecords = false, bool canReadPersonAttributes = false) => Task.FromResult(page);
        public Task<IReadOnlyList<FormCatalogUsageRow>> ListUsesAsync(IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken)
        {
            RequestedIds.Add([.. catalogIds]);
            return Task.FromResult<IReadOnlyList<FormCatalogUsageRow>>(uses.Where(use => catalogIds.Contains(use.CatalogId)).ToArray());
        }
        public async Task<IReadOnlyList<FormCatalogItemLabelRow>> ListItemLabelsAsync(IReadOnlyCollection<Guid> itemIds,
            IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
            (await ListItemsByIdsAsync(itemIds, catalogIds, cancellationToken)).Select(item => item.ToLabel()).ToArray();

        public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListItemsByIdsAsync(IReadOnlyCollection<Guid> itemIds,
            IReadOnlyCollection<Guid> catalogIds, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<bool> ExistsActiveItemAsync(Guid catalogId, Guid itemId, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListAllItemsAsync(Guid catalogId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<FormCatalogStoredItemRow>> ListOfferItemsAsync(Guid catalogId, CancellationToken cancellationToken, string? fieldValueContainmentJson = null, int limit = 201) => throw new NotSupportedException();
        public Task<FormCatalogSourceRow?> FindSourceAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FormCatalogStoredRow?> FindAsync(Guid id, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<int> CountUsageAsync(Guid catalogId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<FormCatalogFieldUsageRow>> ListFieldUsageAsync(Guid catalogId, IReadOnlyCollection<Guid> fieldIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> ExistsSourceUsageAsync(Guid catalogId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<IReadOnlyList<FormCatalogItemUsageRow>> ListItemUsesAsync(Guid catalogId, IReadOnlyCollection<Guid> itemIds, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FormCatalogMaximumOfferRow> FindMaximumOfferSizeAsync(Guid catalogId, string? fixedContainmentJson, IReadOnlyCollection<Guid> personFieldIds, CancellationToken cancellationToken, Guid? groupByFieldId = null) => throw new NotSupportedException();
        public Task<int> CountActiveItemsAsync(Guid catalogId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<long?> FindItemsRevisionAsync(Guid id, CancellationToken ct) => throw new NotSupportedException();
        public Task<ArquitecturaBase.Application.Common.Pagination.PagedResult<FormCatalogItemResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<ArquitecturaBase.Application.Common.Pagination.PagedResult<FormRuleConditionChoiceResponse>> ListConditionChoicesAsync(
            Guid catalogId, ListFormCatalogItemsRequest request, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<FormCatalogDetailSummaryRow> FindDetailSummaryAsync(Guid catalogId, FormCatalogSummaryReadRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
