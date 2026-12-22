using ArquitecturaBase.Application.Common.Pagination;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using System.Text.Json.Serialization;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Models;

public sealed record ListFormCatalogsRequest : PagedRequest
{
    /// <summary>Every column with a datum, by the id of its column in the front (OT1-C, 2026-11-22): «De dónde salen» is
    /// <c>kind</c>, in the order its kinds were declared, and «Estado» is <c>state</c>, the active catalogs first.</summary>
    public static readonly IReadOnlyCollection<string> SortableFields = ["name", "kind", "revision", "optionsCount", "usageCount", "state"];

    public string? Kind { get; init; }
    public string? State { get; init; }
    public string DisplayCulture { get; init; } = "es";
    // CP1-A: a folder with its subfolders, or the items without a folder (WithoutFolder).
    public Guid? FolderId { get; init; }
    public bool WithoutFolder { get; init; }
}

public sealed record ListFormCatalogItemsRequest : PagedRequest
{
    public static readonly IReadOnlyCollection<string> SortableFields = ["position", "code", "text", "isActive"];

    public bool? IsActive { get; init; }
    public IReadOnlyList<Guid> Ids { get; init; } = [];
    public bool IncludeRevision { get; init; }
    public string DisplayCulture { get; init; } = "es";
}

public sealed record FormCatalogItemsPageResponse(IReadOnlyList<FormCatalogItemResponse> Items, int Page, int PageSize, int TotalCount,
    int TotalPages, bool HasPrevious, bool HasNext)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public long? CatalogRevision { get; init; }
}

/// <summary>
/// Only modified rows are sent. ItemId distinguishes saved rows; LocalId correlates unsaved rows.
/// Fields is a delta: an absent key keeps the stored value and null clears it.
/// </summary>
public sealed record FormCatalogManualItemSaveRequest(
    string? LocalId,
    Guid? ItemId,
    string? Code,
    IReadOnlyDictionary<string, string?>? Text,
    IReadOnlyDictionary<string, string?>? Detail,
    bool IsActive, string? Value = null, IReadOnlyDictionary<string, string?>? Fields = null);

public sealed record CreateManualCatalogRequest(
    IReadOnlyDictionary<string, string?>? Name,
    IReadOnlyDictionary<string, string?>? Description,
    IReadOnlyList<FormCatalogManualItemSaveRequest?>? Items, string? ValueType = null,
    IReadOnlyList<FormCatalogFieldSaveRequest?>? Fields = null, FormCatalogPresentation? Presentation = null,
    Guid? RequestId = null);

public sealed record UpdateManualCatalogRequest(
    long? ExpectedRevision,
    IReadOnlyDictionary<string, string?>? Name,
    IReadOnlyDictionary<string, string?>? Description,
    IReadOnlyList<FormCatalogManualItemSaveRequest?>? Items,
    IReadOnlyList<FormCatalogManualItemMoveRequest?>? Moves = null, bool? IsActive = null, FormCatalogItemSortRequest? Sort = null, IReadOnlyList<FormCatalogFieldSaveRequest?>? Fields = null,
    FormCatalogPresentation? Presentation = null, IReadOnlyList<Guid>? ConfirmFieldRemovals = null, IReadOnlyList<Guid>? DeleteItemIds = null);

public sealed record FormCatalogManualItemMoveRequest(Guid? ItemId, string? Direction);

/// <summary>
/// Orders every option of the catalog when saving. Column is "text", "code" or the id of an active field; options that tie keep
/// their current order and those without a value go last in both directions.
/// </summary>
public sealed record FormCatalogItemSortRequest(string? Column, bool Descending = false);

public sealed record DeleteFormCatalogRequest(long? ExpectedRevision);

public sealed record FormCatalogUsageRow(
    Guid CatalogId,
    string Kind,
    string? NameJson,
    int Count,
    int VersionCount = 0,
    int ResponseCount = 0);

public sealed record FormCatalogDeletionUseResponse(
    string Kind,
    string? Name,
    int Count)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? VersionCount { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public int? ResponseCount { get; init; }
}

public sealed record FormCatalogDeletionResponse(
    bool CanDelete,
    long Revision,
    int? ItemsCount,
    IReadOnlyList<FormCatalogDeletionUseResponse> Uses);

public sealed record FormCatalogListItemResponse(
    Guid Id,
    string Name,
    string? Description,
    string Origin,
    int? OptionsCount,
    int? UsageCount,
    string State,
    string? StateReason,
    bool CanEdit, string ValueType = "Text")
{
    /// <summary>The emoji of the catalog (IW1-B); omitted without one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    /// <summary>Whether the catalog can be deleted, its revision and total options, and what uses it; absent in External and unapproved proposals.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FormCatalogDeletionResponse? Deletion { get; init; }
}

public sealed record FormCatalogsPageResponse(
    IReadOnlyList<FormCatalogListItemResponse> Items,
    int Page,
    int PageSize,
    int TotalCount,
    FormCatalogFilterCounts FilterCounts)
{
    public int TotalPages => PageSize <= 0 ? 0 : (int)Math.Ceiling(TotalCount / (double)PageSize);

    public bool HasPrevious => Page > 1;

    public bool HasNext => Page < TotalPages;
}

public sealed record FormCatalogFilterCounts(FormCatalogOriginCounts ByKind);

public sealed record FormCatalogOriginCounts(int All, int Manual, int Filters)
{
    /// <summary>Catalogs an installed module keeps; written only when there is one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public int External { get; init; }
}

public sealed record FormCatalogDetailResponse(
    Guid Id,
    string Key,
    IReadOnlyDictionary<string, string> Name,
    IReadOnlyDictionary<string, string> Description,
    string OriginalCulture,
    string Kind,
    long Revision,
    bool IsActive,
    int? ItemsCount,
    int? UsageCount,
    string? UnavailableReasonCode,
    FormCatalogFilterDefinition? Filters = null, FormCatalogProposalResponse? Proposal = null, string ValueType = "Text",
    IReadOnlyList<FormCatalogFieldResponse>? Fields = null, FormCatalogPresentation? Presentation = null,
    FormCatalogPresentationCheckResponse? PresentationCheck = null)
{
    /// <summary>When the source of an External catalog last answered or failed, and why; absent in the others.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FormCatalogFeedResponse? Feed { get; init; }

    /// <summary>The emoji of the catalog (IW1-B); omitted without one.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? Icon { get; init; }

    /// <summary>Whether the catalog can be deleted, its revision and total options, and what uses it; absent in External and unapproved proposals.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public FormCatalogDeletionResponse? Deletion { get; init; }
}

public sealed record FormCatalogFeedResponse(DateTime? RefreshedAtUtc, DateTime? FailedAtUtc, string? FailureCode);

public sealed record FormCatalogItemResponse(
    Guid Id,
    string Code,
    IReadOnlyDictionary<string, string?> Text,
    IReadOnlyDictionary<string, string?> Detail,
    int Position,
    bool IsActive, string? Value,
    IReadOnlyDictionary<string, string> Fields,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> FieldTexts);

public sealed record FormCatalogSaveResponse(
    FormCatalogDetailResponse Catalog,
    IReadOnlyDictionary<string, Guid> ItemIdentityMap, IReadOnlyDictionary<string, Guid>? FieldIdentityMap = null);

public sealed record FormCatalogStoredRow(
    Guid Id,
    string Key,
    string NameJson,
    string DescriptionJson,
    string OriginalCulture,
    string Kind,
    long Revision,
    bool IsActive,
    DateTime CreatedAtUtc,
    Guid? CreatedBy,
    DateTime? ModifiedAtUtc,
    Guid? ModifiedBy,
    int? ItemsCount,
    string? FiltersJson = null,
    string? ProposalEvidenceJson = null, BusinessFormCatalogProposalState? ProposalState = null,
    Guid? ProposalDecidedByUserId = null, DateTime? ProposalDecidedAtUtc = null, string ValueType = "Text",
    string? LastImportSha256 = null, DateTime? LastImportAtUtc = null, string? FieldsJson = null, string? PresentationJson = null,
    Guid? ProposalId = null)
{
    public int UsageCount { get; init; }
    public string? Icon { get; init; }
    public DateTime? FeedRefreshedAtUtc { get; init; }
    public DateTime? FeedFailedAtUtc { get; init; }
    public string? FeedFailureCode { get; init; }
}

public sealed record FormCatalogStoredItemRow(
    Guid Id,
    Guid CatalogId,
    string Code,
    string? TextEs,
    string? TextEn,
    string? DetailEs,
    string? DetailEn,
    int Position,
    bool IsActive, string? Value = null, string FieldValuesJson = "{}")
{
    // The text written in a culture, or null when the option has no text in it.
    public string? TextIn(string culture) => Present(culture == "en" ? TextEn : TextEs);

    // The text in the requested culture or, without a translation, in the other one: a stored option always has its original.
    public string TextFor(string culture) => FormCatalogItemLabelRow.TextFor(TextEs, TextEn, culture);

    public FormCatalogItemLabelRow ToLabel() => new(Id, CatalogId, TextEs, TextEn);

    public string? DetailIn(string culture) => Present(culture == "en" ? DetailEn : DetailEs);

    public string? DetailFor(string culture) => DetailIn(culture) ?? DetailIn(culture == "en" ? "es" : "en");

    private static string? Present(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;
}

/// <summary>
/// What a save that changes only some options needs from the rest (EC-7): how many options the catalog has, its last position and
/// the requested codes, in any case, that options outside the save hold.
/// </summary>
public sealed record FormCatalogItemFactsRow(int Count, int LastPosition, IReadOnlyList<string> TakenCodes);

public sealed record FormCatalogItemLabelRow(Guid Id, Guid CatalogId, string? TextEs, string? TextEn)
{
    public string TextFor(string culture) => TextFor(TextEs, TextEn, culture);

    internal static string TextFor(string? spanish, string? english, string culture)
    {
        var (preferred, alternative) = culture == "en" ? (english, spanish) : (spanish, english);
        return !string.IsNullOrWhiteSpace(preferred) ? preferred : string.IsNullOrWhiteSpace(alternative) ? "" : alternative;
    }
}

public sealed record FormCatalogMaximumOfferRow(int Maximum, string ValuesJson, int? Groups = null, int? LargestGroup = null)
{ public override string ToString() => "FormCatalogMaximumOfferRow { Content = [REDACTED] }"; }
