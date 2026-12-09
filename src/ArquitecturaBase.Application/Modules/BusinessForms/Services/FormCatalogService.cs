using System.Text.Json;
using System.Globalization;
using ArquitecturaBase.Application.Common.Pagination;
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
        return await WithUsageAndDeletionAsync(result, access.Value, canReadForms, cancellationToken);
    }

    public async Task<Result<FormCatalogSaveResponse>> UpdateManualAsync(Guid id, UpdateManualCatalogRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        var result = await unitOfWork.ExecuteInTransactionAsync(ct => UpdateCoreAsync(id, request, ct), CommitPolicy.OnSuccess, cancellationToken);
        return await WithUsageAndDeletionAsync(result, access.Value, canReadForms, cancellationToken);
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
        if (row.PresentationJson is not null)
        {
            var items = await reader.ListAllItemsAsync(id, cancellationToken);
            return await FormCatalogFieldPresentation.DescribeAsync(detail, row.FieldsJson, row.PresentationJson, items,
                reader, canReadForms, cancellationToken);
        }
        var fields = FormCatalogFieldPolicy.ReadFields(row.FieldsJson);
        var summary = row.FieldsJson is null ? null : await reader.FindDefaultDetailSummaryAsync(id,
            fields.Select(field => field.Id).ToArray(), FormCatalogFieldPresentation.Cultures(detail.Name), cancellationToken);
        return await FormCatalogFieldPresentation.DescribeAsync(detail, fields, null, [], reader, canReadForms, cancellationToken, summary: summary);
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
        var row = await reader.FindAsync(id, cancellationToken);
        if (row is null) return FormCatalogErrors.NotFound;
        var fields = FormCatalogFieldPolicy.ReadFields(row.FieldsJson);
        if (row.Kind != "Manual" || !FormCatalogPresentationPolicy.ValidConfiguration(request.Presentation, fields, row.ValueType))
            return FieldErrors.On(FormCatalogErrors.PresentationInvalid, "presentation");
        var items = await reader.ListAllItemsAsync(id, cancellationToken);
        var active = items.Where(item => item.IsActive).ToArray();
        var values = active.Select(item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson)).ToArray();
        var selectedFields = FormCatalogFieldPresentation.FieldsForPresentation(request.Presentation, fields);
        var choices = await FormCatalogFieldPresentation.ReferencedChoicesAsync(selectedFields, values, reader, cancellationToken);
        return FormCatalogFieldPresentation.Check(request.Presentation, selectedFields, active, choices, row.ValueType,
            FormCatalogFieldPresentation.Cultures(ReadTexts(row.NameJson)), values);
    }

    private async Task<Result<FormCatalogSaveResponse>> CreateCoreAsync(CreateManualCatalogRequest request, CancellationToken ct)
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
        var fields = await fieldRecorder.PrepareAsync(catalog, [], request.Fields, request.Presentation, [], canReadForms, ct);
        if (fields.IsFailure) return fields.Error;
        var recorded = recorder.Record(catalog, [], request.Items!, fieldContext: fields.Value.Context);
        if (recorded.IsFailure) return recorded.Error;
        repository.Add(catalog);
        var detail = await FormCatalogFieldPresentation.DescribeAsync(Map(catalog, recorded.Value.Items.Count) with
        {
            Proposal = await FormCatalogProposalPresentation.ReadAsync(catalog.ProposalEvidenceJson, catalog.ProposalState,
                catalog.ProposalDecidedByUserId, catalog.ProposalDecidedAtUtc, users, ct),
        }, catalog.FieldsJson,
            catalog.PresentationJson, FormCatalogFieldPresentation.ToRows(recorded.Value.Items), reader, canReadForms, ct, fields.Value.Context.Sources);
        return new FormCatalogSaveResponse(detail, recorded.Value.IdentityMap, fields.Value.IdentityMap);
    }

    // F24: the catalog a repeated creation made before, with the identities its items and fields took (an option by its code, a field by
    // its key). It answers only a request the catalog still matches; any other content under the same id is a conflict.
    private async Task<Result<FormCatalogSaveResponse>> ReplayAsync(BusinessFormCatalog existing, CreateManualCatalogRequest request, CancellationToken ct)
    {
        var items = await repository.ListItemsAsync(existing.Id, ct);
        if (!FormCatalogCreationReplayPolicy.Matches(existing, items, request)) return FormDefinitionErrors.RequestConflict;
        var detail = await GetAsync(existing.Id, ct);
        if (detail.IsFailure) return detail.Error;
        var byCode = items.ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);
        var byKey = FormCatalogFieldPolicy.ReadFields(existing.FieldsJson).ToDictionary(field => field.Key, StringComparer.Ordinal);
        return new FormCatalogSaveResponse(detail.Value,
            request.Items!.ToDictionary(sent => sent!.LocalId!, sent => byCode[sent!.Code!.Trim()].Id, StringComparer.Ordinal),
            (request.Fields ?? []).ToDictionary(sent => sent!.LocalId!, sent => byKey[sent!.Key!].Id, StringComparer.Ordinal));
    }

    private async Task<Result<FormCatalogSaveResponse>> UpdateCoreAsync(Guid id, UpdateManualCatalogRequest request, CancellationToken ct)
    {
        // F16: deleting an option takes the definitions' lock first, in the capture's order, so no rule, suggestion or response saves one it names.
        if (request.DeleteItemIds is { Count: > 0 }) await repository.LockDefinitionsAsync(ct);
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
        var storedItems = await repository.ListItemsAsync(id, ct);
        var deletion = await CheckDeletionAsync(id, storedItems, request, ct);
        if (deletion.IsFailure) return deletion.Error;
        // The fields are checked against the options that stay: a deleted one does not need to convert or be unique.
        var keptItems = storedItems.Where(item => request.DeleteItemIds?.Contains(item.Id) != true).ToList();
        var fields = await fieldRecorder.PrepareAsync(catalog, keptItems, request.Fields, request.Presentation, request.ConfirmFieldRemovals, canReadForms, ct);
        if (fields.IsFailure) return fields.Error;
        var recorded = recorder.Record(catalog, storedItems, request.Items!, request.Moves, request.Sort, fields.Value.Context, request.DeleteItemIds);
        if (recorded.IsFailure) return recorded.Error;
        var updated = catalog.UpdateManual(request.ExpectedRevision!.Value, FormCatalogProposalPolicy.Texts(request.Name), FormCatalogProposalPolicy.Texts(request.Description), request.IsActive);
        if (updated.IsFailure) return updated.Error;
        var detail = await FormCatalogFieldPresentation.DescribeAsync(Map(catalog, recorded.Value.Items.Count) with
        {
            Proposal = await FormCatalogProposalPresentation.ReadAsync(catalog.ProposalEvidenceJson, catalog.ProposalState,
                catalog.ProposalDecidedByUserId, catalog.ProposalDecidedAtUtc, users, ct),
        }, catalog.FieldsJson,
            catalog.PresentationJson, FormCatalogFieldPresentation.ToRows(recorded.Value.Items), reader, canReadForms, ct, fields.Value.Context.Sources);
        return new FormCatalogSaveResponse(detail, recorded.Value.IdentityMap, fields.Value.IdentityMap);
    }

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

    private async Task<Result<FormCatalogSaveResponse>> WithUsageAndDeletionAsync(Result<FormCatalogSaveResponse> result, Guid actor,
        bool canReadForms, CancellationToken cancellationToken)
    {
        if (result.IsFailure) return result.Error;
        var response = result.Value;
        int? usageCount = canReadForms ? await reader.CountUsageAsync(response.Catalog.Id, cancellationToken) : null;
        var state = response.Catalog.Proposal is { State: var s } ? Enum.Parse<BusinessFormCatalogProposalState>(s) : (BusinessFormCatalogProposalState?)null;
        var deletion = await DescribeDeletionAsync(response.Catalog.Id, response.Catalog.Kind, state, response.Catalog.Revision,
            response.Catalog.ItemsCount, actor, canReadForms, cancellationToken);
        return response with { Catalog = response.Catalog with { UsageCount = usageCount, Deletion = deletion } };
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
        Feed = row.Kind == FormCatalogKindPolicy.External ? new FormCatalogFeedResponse(row.FeedRefreshedAtUtc, row.FeedFailedAtUtc, row.FeedFailureCode) : null,
    };

    private static FormCatalogDetailResponse Map(BusinessFormCatalog catalog, int itemCount) => new(catalog.Id, catalog.Key,
        ReadTexts(catalog.NameJson), ReadTexts(catalog.DescriptionJson), catalog.OriginalCulture, catalog.Kind.ToString(), catalog.Revision, catalog.IsActive,
        itemCount, null, null, ValueType: catalog.ValueType.ToString());

    private static Dictionary<string, string> ReadTexts(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("The stored catalog text is invalid.");

    private static string Culture() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";

}
