using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

public sealed record FormCatalogFilterCondition(string? Column, string? Operator, string? Value);

public sealed record FormCatalogFilterDefinition(
    string? TextColumn,
    string? DetailColumn,
    IReadOnlyList<FormCatalogFilterCondition?>? Conditions,
    bool ExcludeRecipient,
    string? SortColumn,
    bool SortDescending);

public sealed record FormCatalogFilterPreviewRequest(Guid SampleUserId, FormCatalogFilterDefinition? Filters);

// A page of the sample people of a Filters catalog, which the preview takes one of (K4).
public sealed record FormCatalogFilterOptionsRequest : PagedRequest
{
    public static readonly IReadOnlyCollection<string> SortableFields = ["name"];

}

public sealed record FormCatalogFilterSampleUserResponse(Guid Id, string Name);

public sealed record FormCatalogFilterChoiceResponse(string Key, string Label);

public sealed record FormCatalogFilterColumnResponse(
    string Key,
    string DataType,
    bool CanDisplay,
    bool CanFilter,
    bool CanSort,
    IReadOnlyList<string> Operators,
    IReadOnlyList<FormCatalogFilterChoiceResponse>? Choices);

public sealed record FormCatalogFilterOptionsResponse(
    string Source,
    IReadOnlyList<FormCatalogFilterColumnResponse> Columns);

public sealed record FormCatalogFilterOptionResponse(Guid Id, string Text, string? Detail)
{
    public bool CanSend => !string.IsNullOrWhiteSpace(Text) && Text.Length <= BusinessFormCatalogItem.MaxTextLength
        && (Detail is null || Detail.Length <= BusinessFormCatalogItem.MaxDetailLength);
}

public sealed record FormCatalogFilterPreviewResponse(
    IReadOnlyList<FormCatalogFilterOptionResponse> Items,
    int TotalCount,
    bool ExceedsLimit);

public sealed record CreateFiltersCatalogRequest(
    IReadOnlyDictionary<string, string?>? Name,
    IReadOnlyDictionary<string, string?>? Description,
    FormCatalogFilterDefinition? Filters, Guid? RequestId = null);

public sealed record UpdateFiltersCatalogRequest(
    long? ExpectedRevision,
    IReadOnlyDictionary<string, string?>? Name,
    IReadOnlyDictionary<string, string?>? Description,
    FormCatalogFilterDefinition? Filters, bool? IsActive = null);
