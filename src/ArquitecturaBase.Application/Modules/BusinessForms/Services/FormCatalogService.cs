using System.Text.Json;
using System.Globalization;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormCatalogService(IFormCatalogRepository repository, IFormCatalogReader reader,
    IUnitOfWork unitOfWork,
    IRequestValidator validator, FormCatalogAccessGuard accessGuard, IUserReader users, FormCatalogItemRecorder recorder, FormCatalogFieldRecorder fieldRecorder) : IFormCatalogService
{
    public async Task<Result<FormCatalogSaveResponse>> CreateManualAsync(CreateManualCatalogRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var original = FormCatalogOriginalTextPolicy.Validate(Culture(), request.Name, request.Items, request.Fields);
        if (original.IsFailure) return original.Error;
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        var result = await unitOfWork.ExecuteInTransactionAsync(ct => CreateCoreAsync(request, ct), CommitPolicy.OnSuccess, cancellationToken);
        return await DescribeSavedAsync(result, access.Value, canReadForms, cancellationToken);
    }

    public async Task<Result<FormCatalogSaveResponse>> UpdateManualAsync(Guid id, UpdateManualCatalogRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        var result = await unitOfWork.ExecuteInTransactionAsync(ct => UpdateCoreAsync(id, request, ct), CommitPolicy.OnSuccess, cancellationToken);
        return await DescribeSavedAsync(result, access.Value, canReadForms, cancellationToken);
    }

    public async Task<Result> DeleteAsync(Guid id, DeleteFormCatalogRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (request.ExpectedRevision is null or < 1 or > 9007199254740991)
            return FieldErrors.On(FormCatalogErrors.ContentInvalid, "expectedRevision");
        return await unitOfWork.ExecuteInTransactionAsync(ct => DeleteCoreAsync(id, request.ExpectedRevision.Value, ct),
            CommitPolicy.OnSuccess, cancellationToken);
    }

    public async Task<Result<FormCatalogDetailResponse>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken);
        if (access.IsFailure) return access.Error;
        var row = await reader.FindAsync(id, cancellationToken);
        if (row is null) return FormCatalogErrors.NotFound;
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        int? usageCount = canReadForms ? row.UsageCount : null;
        var deletion = await DescribeDeletionAsync(row.Id, row.Kind, row.ProposalState, row.Revision, row.ItemsCount,
            access.Value, canReadForms, cancellationToken);
        var detail = Map(row, usageCount, null) with
        {
            Proposal = await FormCatalogProposalPresentation.ReadAsync(
                row.ProposalEvidenceJson, row.ProposalState, row.ProposalDecidedByUserId, row.ProposalDecidedAtUtc, users, cancellationToken),
            Deletion = deletion,
        };
        var fields = FormCatalogFieldPolicy.ReadFields(row.FieldsJson);
        var presentation = FormCatalogFieldPresentation.Read(row.PresentationJson);
        var summary = row.FieldsJson is null && presentation is null ? null : await reader.FindDetailSummaryAsync(id,
            FormCatalogFieldPresentation.SummaryRequest(detail, fields, presentation), cancellationToken);
        return await FormCatalogFieldPresentation.DescribeAsync(detail, fields, presentation, [], reader,
            canReadForms, cancellationToken, summary: summary);
    }

    public async Task<Result<FormCatalogsPageResponse>> ListAsync(ListFormCatalogsRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var localized = request with { DisplayCulture = Culture() };
        var canEdit = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.CatalogsManage, cancellationToken);
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        var page = await reader.FindPageAsync(localized, canEdit, canReadForms, cancellationToken);
        var deletableIds = page.Items.Where(item => item.Deletion is not null).Select(item => item.Id).ToArray();
        if (deletableIds.Length == 0) return page;
        var uses = (await reader.ListUsesAsync(deletableIds, cancellationToken)).ToLookup(use => use.CatalogId);
        var canReadRecords = canReadForms && await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.RecordsRead, cancellationToken);
        var canReadPersonAttributes = await FormCatalogDeletionPolicy.CanReadPersonAttributesAsync(access.Value, accessGuard, cancellationToken);
        return page with
        {
            Items = page.Items.Select(item => item.Deletion is not { } current ? item : item with
            {
                Deletion = FormCatalogDeletionPolicy.DescribeDeletable(current.Revision, current.ItemsCount, uses[item.Id],
                    localized.DisplayCulture, canReadForms, canReadRecords, canReadPersonAttributes),
            }).ToArray(),
        };
    }

    public async Task<Result<FormCatalogItemsPageResponse>> ListItemsAsync(Guid id, ListFormCatalogItemsRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        if (await reader.FindItemsRevisionAsync(id, cancellationToken) is not { } revision) return FormCatalogErrors.NotFound;
        var localized = request with { DisplayCulture = Culture() };
        var page = await reader.ListItemsAsync(id, localized, cancellationToken);
        // An editor can adopt a page fetched in parallel with its detail only if no catalog edit committed while the page was read.
        var matchingRevision = request.IncludeRevision && await reader.FindItemsRevisionAsync(id, cancellationToken) == revision;
        return new FormCatalogItemsPageResponse(page.Items, page.Page, page.PageSize, page.TotalCount, page.TotalPages, page.HasPrevious, page.HasNext)
        {
            CatalogRevision = matchingRevision ? revision : null,
        };
    }

    // A question's own presentation: the same check as the catalog's, over every active option and in each catalog language.
    public async Task<Result<FormCatalogPresentationCheckResponse>> CheckPresentationAsync(Guid id, FormCatalogPresentationCheckRequest request,
        CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var row = await reader.FindSourceAsync(id, cancellationToken);
        if (row is null) return FormCatalogErrors.NotFound;
        var fields = FormCatalogFieldPolicy.ReadFields(row.FieldsJson);
        if (row.Kind != "Manual" || !FormCatalogPresentationPolicy.ValidConfiguration(request.Presentation, fields, row.ValueType))
            return FieldErrors.On(FormCatalogErrors.PresentationInvalid, "presentation");
        var cultures = FormCatalogFieldPresentation.Cultures(ReadTexts(row.NameJson));
        var summary = await reader.FindDetailSummaryAsync(id,
            FormCatalogFieldPresentation.SummaryRequest(row.ValueType, fields, request.Presentation, cultures), cancellationToken);
        return summary.PresentationCheck;
    }

    private async Task<Result<FormCatalogSaved>> CreateCoreAsync(CreateManualCatalogRequest request, CancellationToken ct)
    {
        var name = FormCatalogProposalPolicy.Texts(request.Name);
        var description = FormCatalogProposalPolicy.Texts(request.Description);
        var catalog = BusinessFormCatalog.CreateManual(Culture(), name, description,
            Enum.Parse<BusinessFormCatalogValueType>(request.ValueType ?? "Text"));
        // F24: the key lock of the request goes first; a repeated request finds the catalog it created and answers with it.
        if (request.RequestId is { } requestId) await repository.LockKeyAsync("request:" + requestId.ToString("N"), ct);
        await LockCatalogsAsync(catalog.Id, request.Fields, ct);
        var access = await accessGuard.CheckAsync(true, ct);
        if (access.IsFailure) return access.Error;
        if (request.RequestId is { } repeated && await repository.GetByCreationRequestAsync(access.Value, repeated, ct) is { } existing)
            return await ReplayAsync(existing, request, ct);
        if (request.RequestId is { } created) catalog.AssignCreationRequest(created);
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, ct);
        var fields = await fieldRecorder.PrepareAsync(catalog, [], request.Fields, request.Presentation, [], canReadForms, ct, request.Items);
        if (fields.IsFailure) return fields.Error;
        var recorded = recorder.Record(catalog, [], request.Items!, fieldContext: fields.Value.Context);
        if (recorded.IsFailure) return recorded.Error;
        repository.Add(catalog);
        return await SavedAsync(catalog, recorded.Value.Count, recorded.Value.IdentityMap, fields.Value.IdentityMap, ct);
    }

    // F24: the catalog a repeated creation made before, with the identities its items and fields took (an option by its code, a field by
    // its key). It answers only a request the catalog still matches; any other content under the same id is a conflict. Every option is
    // read because the request sends them all.
    private async Task<Result<FormCatalogSaved>> ReplayAsync(BusinessFormCatalog existing, CreateManualCatalogRequest request, CancellationToken ct)
    {
        var items = await repository.ListItemsAsync(existing.Id, ct);
        if (!FormCatalogCreationReplayPolicy.Matches(existing, items, request)) return FormDefinitionErrors.RequestConflict;
        var byCode = items.ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);
        var byKey = FormCatalogFieldPolicy.ReadFields(existing.FieldsJson).ToDictionary(field => field.Key, StringComparer.Ordinal);
        return await SavedAsync(existing, items.Count,
            request.Items!.ToDictionary(sent => sent!.LocalId!, sent => byCode[sent!.Code!.Trim()].Id, StringComparer.Ordinal),
            (request.Fields ?? []).ToDictionary(sent => sent!.LocalId!, sent => byKey[sent!.Key!].Id, StringComparer.Ordinal), ct);
    }

    private async Task<Result<FormCatalogSaved>> UpdateCoreAsync(Guid id, UpdateManualCatalogRequest request, CancellationToken ct)
    {
        // F16 (A5): deleting an option holds only the catalog's lock. A response, a draft, rules, suggestions, another catalog's option
        // or a person's data that names one takes that lock too before saving, so none saves it between the check and the deletion.
        await LockCatalogsAsync(id, request.Fields, ct);
        var access = await accessGuard.CheckAsync(true, ct);
        if (access.IsFailure) return access.Error;
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, ct);
        var catalog = await repository.GetAsync(id, ct);
        if (catalog is null) return FormCatalogErrors.NotFound;
        if (catalog.Kind == BusinessFormCatalogKind.External) return FormCatalogErrors.ReadOnly;
        if (catalog.Revision != request.ExpectedRevision) return FormCatalogErrors.RevisionConflict;
        var original = FormCatalogOriginalTextPolicy.Validate(catalog.OriginalCulture, request.Name, request.Items, request.Fields);
        if (original.IsFailure) return original.Error;
        if (request.IsActive == false && catalog.IsActive && await reader.ExistsSourceUsageAsync(id, ct)) return FormCatalogErrors.SourceInUse;
        // EC-7: a save whose fields keep every stored value valid reads only the options it changes; ordering, deleting or a field
        // change that reviews the stored values reads them all.
        var partial = request is { Moves: null or { Count: 0 }, Sort: null, DeleteItemIds: null or { Count: 0 } }
            && FormCatalogFieldPolicy.KeepsStoredValues(FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson), request.Fields);
        var recorded = partial ? await RecordChangedItemsAsync(catalog, request, canReadForms, ct) : await RecordAllItemsAsync(catalog, request, canReadForms, ct);
        if (recorded.IsFailure) return recorded.Error;
        var updated = catalog.UpdateManual(request.ExpectedRevision!.Value, FormCatalogProposalPolicy.Texts(request.Name), FormCatalogProposalPolicy.Texts(request.Description), request.IsActive);
        if (updated.IsFailure) return updated.Error;
        return await SavedAsync(catalog, recorded.Value.Items.Count, recorded.Value.Items.IdentityMap, recorded.Value.FieldIdentityMap, ct);
    }

    private async Task<Result<FormCatalogItemsSaved>> RecordAllItemsAsync(BusinessFormCatalog catalog, UpdateManualCatalogRequest request,
        bool canReadForms, CancellationToken ct)
    {
        var storedItems = await repository.ListItemsAsync(catalog.Id, ct);
        var deletion = await CheckDeletionAsync(catalog.Id, storedItems, request, ct);
        if (deletion.IsFailure) return deletion.Error;
        // The fields are checked against the options that stay: a deleted one does not need to convert or be unique.
        var keptItems = storedItems.Where(item => request.DeleteItemIds?.Contains(item.Id) != true).ToList();
        var fields = await fieldRecorder.PrepareAsync(catalog, keptItems, request.Fields, request.Presentation, request.ConfirmFieldRemovals,
            canReadForms, ct, request.Items);
        if (fields.IsFailure) return fields.Error;
        var context = await fieldRecorder.WithConversionSourcesAsync(fields.Value.Context, ct);
        var recorded = recorder.Record(catalog, storedItems, request.Items!, request.Moves, request.Sort, context, request.DeleteItemIds);
        if (recorded.IsFailure) return recorded.Error;
        return new FormCatalogItemsSaved(recorded.Value, fields.Value.IdentityMap);
    }

    // EC-7: the options this save changes, the active ones a unique value of theirs could repeat and, from SQL, how many options there
    // are, the last position and the codes the rest hold. No field rule changed, so the other stored values stay valid.
    private async Task<Result<FormCatalogItemsSaved>> RecordChangedItemsAsync(BusinessFormCatalog catalog, UpdateManualCatalogRequest request,
        bool canReadForms, CancellationToken ct)
    {
        var inputs = request.Items!;
        var changedIds = inputs.Where(item => item!.ItemId is not null).Select(item => item!.ItemId!.Value).Distinct().ToArray();
        var changed = changedIds.Length == 0 ? [] : await repository.ListItemsByIdAsync(catalog.Id, changedIds, ct);
        var items = changed.Concat(await ListUniqueHoldersAsync(catalog, changed, inputs, ct)).ToList();
        var fields = await fieldRecorder.PrepareAsync(catalog, items, request.Fields, request.Presentation, request.ConfirmFieldRemovals,
            canReadForms, ct, inputs);
        if (fields.IsFailure) return fields.Error;
        var facts = await repository.FindItemFactsAsync(catalog.Id, inputs.Select(item => item!.Code!.Trim()).ToArray(), changedIds, ct);
        var recorded = recorder.Record(catalog, items, inputs, fieldContext: fields.Value.Context, facts: facts);
        if (recorded.IsFailure) return recorded.Error;
        return new FormCatalogItemsSaved(recorded.Value, fields.Value.IdentityMap);
    }

    // The active options outside the save that hold a value an option of the save takes in a unique field: the only ones a repeat can
    // involve, since the stored values were unique and no rule changed.
    private async Task<IReadOnlyList<BusinessFormCatalogItem>> ListUniqueHoldersAsync(BusinessFormCatalog catalog,
        IReadOnlyList<BusinessFormCatalogItem> changed, IReadOnlyList<FormCatalogManualItemSaveRequest?> inputs, CancellationToken ct)
    {
        var unique = FormCatalogFieldPolicy.ReadFields(catalog.FieldsJson).Where(field => field.IsActive && field.Unique).ToArray();
        if (unique.Length == 0) return [];
        var stored = changed.ToDictionary(item => item.Id, item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson));
        var containments = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var values = input!.ItemId is { } itemId && stored.TryGetValue(itemId, out var saved) ? saved : new Dictionary<string, JsonElement>();
            foreach (var field in unique)
            {
                var key = field.Id.ToString("D");
                var raw = input.Fields is { } sent && sent.TryGetValue(key, out var value) ? value
                    : values.TryGetValue(key, out var kept) ? FormCatalogFieldPolicy.Input(kept) : null;
                if (FormCatalogFieldPolicy.Normalize(field with { Required = false }, raw) is { IsSuccess: true, Value: { } canonical })
                    containments.Add(JsonSerializer.Serialize(new Dictionary<string, JsonElement> { [key] = canonical }, JsonSerializerOptions.Web));
            }
        }
        return containments.Count == 0 ? [] : await repository.ListActiveItemsHoldingAsync(catalog.Id, containments, [.. changed.Select(item => item.Id)], ct);
    }

    private async Task<FormCatalogSaved> SavedAsync(BusinessFormCatalog catalog, int itemsCount, IReadOnlyDictionary<string, Guid> itemIdentityMap,
        IReadOnlyDictionary<string, Guid> fieldIdentityMap, CancellationToken ct) =>
        new(Map(catalog, itemsCount) with
        {
            Proposal = await FormCatalogProposalPresentation.ReadAsync(catalog.ProposalEvidenceJson, catalog.ProposalState,
                catalog.ProposalDecidedByUserId, catalog.ProposalDecidedAtUtc, users, ct),
        }, catalog.FieldsJson, catalog.PresentationJson, itemIdentityMap, fieldIdentityMap);

    private sealed record FormCatalogItemsSaved(FormCatalogItemsRecorded Items, IReadOnlyDictionary<string, Guid> FieldIdentityMap);

    // Only an option nothing uses is deleted: no response chose it, no option's field or person's data holds it and no filter
    // or condition of a form names it. Otherwise it can only be deactivated. Read under the catalog lock.
    private async Task<Result> CheckDeletionAsync(Guid id, IReadOnlyList<BusinessFormCatalogItem> storedItems, UpdateManualCatalogRequest request,
        CancellationToken ct)
    {
        var deletions = request.DeleteItemIds ?? [];
        if (deletions.Count == 0) return Result.Success();
        if (deletions.Any(itemId => storedItems.All(item => item.Id != itemId))) return FormCatalogErrors.ItemNotFound;
        var touched = request.Items!.Where(item => item?.ItemId is not null).Select(item => item!.ItemId!.Value)
            .Concat(request.Moves?.Where(move => move?.ItemId is not null).Select(move => move!.ItemId!.Value) ?? []).ToHashSet();
        for (var index = 0; index < deletions.Count; index++)
            if (touched.Contains(deletions[index])) return FieldErrors.On(FormCatalogErrors.ContentInvalid, $"deleteItemIds[{index}]");
        var uses = (await reader.ListItemUsesAsync(id, deletions, ct)).ToLookup(use => use.ItemId, use => use.Kind);
        for (var index = 0; index < deletions.Count; index++)
            if (uses[deletions[index]].Any())
                return FieldErrors.OnWithMetadata(FormCatalogErrors.FieldDetails(FormCatalogErrors.ItemInUse,
                    new Dictionary<string, object?> { ["uses"] = uses[deletions[index]].Distinct().ToArray() }), $"deleteItemIds[{index}]");
        return Result.Success();
    }

    private async Task<Result> DeleteCoreAsync(Guid id, long expectedRevision, CancellationToken ct)
    {
        // BC1-A: hold the catalog across the reference check and deletion. Folders are locked last.
        await repository.LockAsync(id, ct);
        var catalog = await repository.GetForDeletionAsync(id, ct);
        await repository.LockFoldersAsync(ct);
        var access = await accessGuard.CheckAsync(true, ct);
        if (access.IsFailure) return access.Error;
        if (catalog is null) return FormCatalogErrors.NotFound;
        if (catalog.Kind == BusinessFormCatalogKind.External) return FormCatalogErrors.ReadOnly;
        if (catalog.ProposalState is BusinessFormCatalogProposalState.Pending or BusinessFormCatalogProposalState.Discarded
            || catalog.Revision != expectedRevision)
        {
            return FormCatalogErrors.RevisionConflict;
        }
        var uses = await reader.ListUsesAsync([id], ct);
        if (uses.Count > 0)
        {
            var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, ct);
            var canReadRecords = canReadForms && await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.RecordsRead, ct);
            var canReadPersonAttributes = await FormCatalogDeletionPolicy.CanReadPersonAttributesAsync(access.Value, accessGuard, ct);
            return FormCatalogDeletionPolicy.InUseError(
                FormCatalogDeletionPolicy.MapUses(uses, Culture(), canReadForms, canReadRecords, canReadPersonAttributes));
        }
        await repository.RemoveDependentsAsync(id, ct);
        repository.Remove(catalog);
        return Result.Success();
    }

    private async Task LockCatalogsAsync(Guid id, IReadOnlyList<FormCatalogFieldSaveRequest?>? fields, CancellationToken ct)
    {
        // An inactive field can change its source or rules too, and is then validated against that source.
        var sourceIds = fields?.Where(field => field?.SourceCatalogId is not null).Select(field => field!.SourceCatalogId!.Value) ?? [];
        foreach (var catalogId in sourceIds.Append(id).Distinct().Order()) await repository.LockAsync(catalogId, ct);
    }

    // The detail of a saved catalog, completed after the commit as GET does: the option counts and the presentation check are read in
    // SQL over every option, so the save itself holds only the options it changes (EC-7).
    private async Task<Result<FormCatalogSaveResponse>> DescribeSavedAsync(Result<FormCatalogSaved> result, Guid actor,
        bool canReadForms, CancellationToken cancellationToken)
    {
        if (result.IsFailure) return result.Error;
        var saved = result.Value;
        var fields = FormCatalogFieldPolicy.ReadFields(saved.FieldsJson);
        var presentation = FormCatalogFieldPresentation.Read(saved.PresentationJson);
        var summary = saved.FieldsJson is null && presentation is null ? null : await reader.FindDetailSummaryAsync(saved.Detail.Id,
            FormCatalogFieldPresentation.SummaryRequest(saved.Detail, fields, presentation), cancellationToken);
        var catalog = await FormCatalogFieldPresentation.DescribeAsync(saved.Detail, fields, presentation, [], reader, canReadForms,
            cancellationToken, summary: summary);
        int? usageCount = canReadForms ? await reader.CountUsageAsync(catalog.Id, cancellationToken) : null;
        var state = catalog.Proposal is { State: var s } ? Enum.Parse<BusinessFormCatalogProposalState>(s) : (BusinessFormCatalogProposalState?)null;
        var deletion = await DescribeDeletionAsync(catalog.Id, catalog.Kind, state, catalog.Revision, catalog.ItemsCount, actor, canReadForms,
            cancellationToken);
        return new FormCatalogSaveResponse(catalog with { UsageCount = usageCount, Deletion = deletion }, saved.ItemIdentityMap, saved.FieldIdentityMap);
    }

    private async Task<FormCatalogDeletionResponse?> DescribeDeletionAsync(Guid id, string kind, BusinessFormCatalogProposalState? proposalState,
        long revision, int? itemsCount, Guid actor, bool canReadForms, CancellationToken cancellationToken)
    {
        if (kind == FormCatalogKindPolicy.External
            || proposalState is BusinessFormCatalogProposalState.Pending or BusinessFormCatalogProposalState.Discarded)
        {
            return null;
        }
        var uses = await reader.ListUsesAsync([id], cancellationToken);
        var canReadRecords = canReadForms && await accessGuard.HasPermissionAsync(actor, BusinessFormsPermissions.RecordsRead, cancellationToken);
        var canReadPersonAttributes = await FormCatalogDeletionPolicy.CanReadPersonAttributesAsync(actor, accessGuard, cancellationToken);
        return FormCatalogDeletionPolicy.Describe(kind, proposalState, revision, itemsCount, uses, Culture(),
            canReadForms, canReadRecords, canReadPersonAttributes);
    }

    private static FormCatalogDetailResponse Map(FormCatalogStoredRow row, int? usageCount, string? unavailableReasonCode) => new(row.Id, row.Key, ReadTexts(row.NameJson),
        ReadTexts(row.DescriptionJson), row.OriginalCulture, row.Kind, row.Revision, row.IsActive, row.ItemsCount, usageCount, unavailableReasonCode,
        row.FiltersJson is null ? null : JsonSerializer.Deserialize<FormCatalogFilterDefinition>(row.FiltersJson, JsonSerializerOptions.Web), ValueType: row.ValueType)
    {
        Icon = row.Icon,
        Feed = row.Kind == FormCatalogKindPolicy.External ? new FormCatalogFeedResponse(row.FeedRefreshedAtUtc, row.FeedFailedAtUtc, row.FeedFailureCode) : null,
    };

    private static FormCatalogDetailResponse Map(BusinessFormCatalog catalog, int itemCount) => new(catalog.Id, catalog.Key,
        ReadTexts(catalog.NameJson), ReadTexts(catalog.DescriptionJson), catalog.OriginalCulture, catalog.Kind.ToString(), catalog.Revision, catalog.IsActive,
        itemCount, null, null, ValueType: catalog.ValueType.ToString()) { Icon = catalog.Icon };

    private static Dictionary<string, string> ReadTexts(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("The stored catalog text is invalid.");

    private static string Culture() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";

}
