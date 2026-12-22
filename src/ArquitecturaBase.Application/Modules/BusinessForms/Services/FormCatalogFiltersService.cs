using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Application.Common.Validation;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Services;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Resources;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal sealed class FormCatalogFiltersService(
    IFormCatalogRepository repository,
    IFormCatalogFilterReader filterReader,
    IUnitOfWork unitOfWork,
    IRequestValidator validator,
    FormCatalogAccessGuard accessGuard, IUserReader users, IFormCatalogReader catalogReader) : IFormCatalogFiltersService
{
    public async Task<Result<FormCatalogFilterOptionsResponse>> GetOptionsAsync(CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(false, cancellationToken);
        if (access.IsFailure) return access.Error;

        var roles = await filterReader.ListRolesAsync(cancellationToken);
        var columns = new[]
        {
            new FormCatalogFilterColumnResponse("name", "text", true, true, true, ["contains", "equals"], null),
            new FormCatalogFilterColumnResponse("role", "text", true, true, true, ["has"],
                roles),
            new FormCatalogFilterColumnResponse("active", "boolean", true, true, true, ["equals"],
                [new("true", FormCatalogTexts.Active), new("false", FormCatalogTexts.Inactive)]),
        };
        return new FormCatalogFilterOptionsResponse("users", columns);
    }

    // The sample people are read apart from the columns, only when their list opens (R5, AB-362), and only by whoever manages.
    public async Task<Result<PagedResult<FormCatalogFilterSampleUserResponse>>> ListSampleUsersAsync(
        FormCatalogFilterOptionsRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        return await filterReader.ListSampleUsersAsync(request, cancellationToken);
    }

    public async Task<Result<FormCatalogFilterPreviewResponse>> PreviewAsync(
        FormCatalogFilterPreviewRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        if (!await filterReader.ExistsActiveSampleUserAsync(request.SampleUserId, cancellationToken))
            return FormCatalogErrors.NotFound;
        var preview = await filterReader.FindPreviewAsync(request.SampleUserId, request.Filters!, cancellationToken);
        return preview with
        {
            Items = preview.Items.Select(item => new FormCatalogFilterOptionResponse(item.Id,
                request.Filters!.TextColumn == "active" ? FormCatalogTexts.ActiveValue(item.Text) : item.Text,
                request.Filters.DetailColumn == "active" && item.Detail is not null
                    ? FormCatalogTexts.ActiveValue(item.Detail) : item.Detail)).ToArray(),
        };
    }

    public async Task<Result<FormCatalogSaveResponse>> CreateAsync(
        CreateFiltersCatalogRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (await validator.ValidateAsync(request, cancellationToken) is { } invalid) return invalid;
        var original = FormCatalogOriginalTextPolicy.Validate(Culture(), request.Name);
        if (original.IsFailure) return original.Error;
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        var filtersJson = JsonSerializer.Serialize(request.Filters, JsonSerializerOptions.Web);
        var created = await unitOfWork.ExecuteInTransactionAsync<Result<FormCatalogSaveResponse>>(async ct =>
        {
            var catalog = BusinessFormCatalog.CreateFilters(Culture(), FormCatalogProposalPolicy.Texts(request.Name), FormCatalogProposalPolicy.Texts(request.Description), filtersJson);
            // F24: a repeated request answers with the catalog it created before.
            if (request.RequestId is { } requestId)
            {
                await repository.LockKeyAsync("request:" + requestId.ToString("N"), ct);
                if (await repository.GetByCreationRequestAsync(access.Value, requestId, ct) is { } existing)
                {
                    // The request id made another kind of catalog: it is not this request.
                    if (existing.Kind != BusinessFormCatalogKind.Filters || existing.FiltersJson is null)
                        return FormDefinitionErrors.RequestConflict;
                    var saved = JsonSerializer.Deserialize<FormCatalogFilterDefinition>(existing.FiltersJson, JsonSerializerOptions.Web)!;
                    var existingUses = await catalogReader.ListUsesAsync([existing.Id], ct);
                    var canReadRecords = canReadForms && await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.RecordsRead, ct);
                    var canReadPersonAttributes = await FormCatalogDeletionPolicy.CanReadPersonAttributesAsync(access.Value, accessGuard, ct);
                    var existingDetail = Map(existing, saved, canReadForms ? await catalogReader.CountUsageAsync(existing.Id, ct) : null) with
                    {
                        Deletion = FormCatalogDeletionPolicy.Describe(existing.Kind.ToString(), existing.ProposalState,
                            existing.Revision, null, existingUses, Culture(), canReadForms, canReadRecords, canReadPersonAttributes),
                    };
                    return Result<FormCatalogSaveResponse>.Success(new FormCatalogSaveResponse(existingDetail, EmptyIdentityMap()));
                }
                catalog.AssignCreationRequest(requestId);
            }
            await repository.LockAsync(catalog.Id, ct);
            repository.Add(catalog);
            var createdDetail = Map(catalog, request.Filters!, canReadForms ? 0 : null) with
            {
                Deletion = FormCatalogDeletionPolicy.DescribeDeletable(catalog.Revision, null, [], Culture(), false, false, false),
            };
            return Result<FormCatalogSaveResponse>.Success(
                new FormCatalogSaveResponse(createdDetail, EmptyIdentityMap()));
        }, CommitPolicy.OnSuccess, cancellationToken);
        return created;
    }

    public async Task<Result<FormCatalogSaveResponse>> UpdateAsync(
        Guid id, UpdateFiltersCatalogRequest request, CancellationToken cancellationToken)
    {
        var access = await accessGuard.CheckAsync(true, cancellationToken);
        if (access.IsFailure) return access.Error;
        if (request.ExpectedRevision is null or < 1 or > 9007199254740991)
            return FieldErrors.On(FormCatalogErrors.ContentInvalid, "expectedRevision");
        var canReadForms = await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.Read, cancellationToken);
        return await unitOfWork.ExecuteInTransactionAsync<Result<FormCatalogSaveResponse>>(async ct =>
        {
            await repository.LockAsync(id, ct);
            var catalog = await repository.GetAsync(id, ct);
            if (catalog is null) return FormCatalogErrors.NotFound;
            if (catalog.ProposalEvidenceJson is not null)
            {
                var content = FormCatalogProposalPolicy.ValidateEdits(request.Name, request.Description, request.Filters, catalog.OriginalCulture);
                if (content.IsFailure) return content.Error;
                var roles = FormCatalogProposalPolicy.ValidateRoles(request.Filters!, await filterReader.ListRolesAsync(ct));
                if (roles.IsFailure) return roles.Error;
            }
            else
            {
                if (await validator.ValidateAsync(request, ct) is { } invalid) return invalid;
                var original = FormCatalogOriginalTextPolicy.Validate(catalog.OriginalCulture, request.Name);
                if (original.IsFailure) return original.Error;
            }
            var result = catalog.UpdateFilters(request.ExpectedRevision.Value, FormCatalogProposalPolicy.Texts(request.Name),
                FormCatalogProposalPolicy.Texts(request.Description), JsonSerializer.Serialize(request.Filters, JsonSerializerOptions.Web), request.IsActive);
            if (result.IsFailure) return result.Error;
            int? usageCount = canReadForms ? await catalogReader.CountUsageAsync(catalog.Id, ct) : null;
            var uses = catalog.ProposalState is BusinessFormCatalogProposalState.Pending or BusinessFormCatalogProposalState.Discarded
                ? [] : await catalogReader.ListUsesAsync([catalog.Id], ct);
            var canReadRecords = canReadForms && await accessGuard.HasPermissionAsync(access.Value, BusinessFormsPermissions.RecordsRead, ct);
            var canReadPersonAttributes = await FormCatalogDeletionPolicy.CanReadPersonAttributesAsync(access.Value, accessGuard, ct);
            var detail = Map(catalog, request.Filters!, usageCount) with
            {
                Proposal = await FormCatalogProposalPresentation.ReadAsync(catalog.ProposalEvidenceJson, catalog.ProposalState,
                    catalog.ProposalDecidedByUserId, catalog.ProposalDecidedAtUtc, users, ct),
                Deletion = FormCatalogDeletionPolicy.Describe(catalog.Kind.ToString(), catalog.ProposalState, catalog.Revision,
                    null, uses, Culture(), canReadForms, canReadRecords, canReadPersonAttributes),
            };
            return new FormCatalogSaveResponse(detail, EmptyIdentityMap());
        }, CommitPolicy.OnSuccess, cancellationToken);
    }

    private static FormCatalogDetailResponse Map(BusinessFormCatalog catalog, FormCatalogFilterDefinition filters,
        int? usageCount) => new(catalog.Id, catalog.Key, ReadTexts(catalog.NameJson), ReadTexts(catalog.DescriptionJson),
        catalog.OriginalCulture, catalog.Kind.ToString(), catalog.Revision, catalog.IsActive, 0, usageCount, null, filters) { Icon = catalog.Icon };

    private static Dictionary<string, Guid> EmptyIdentityMap() => new(StringComparer.Ordinal);

    private static string Culture() => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";

    private static Dictionary<string, string> ReadTexts(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("The stored catalog text is invalid.");
}
