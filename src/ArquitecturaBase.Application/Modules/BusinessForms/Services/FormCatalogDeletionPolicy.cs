using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Authorization;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

/// <summary>
/// Builds the deletion availability and usage breakdown of a catalog (BC1-A), filtering form names, response counts and
/// person-attribute names according to the caller's permissions. Only Manual and Filters catalogs (never External or
/// unapproved assistant proposals) can be deleted.
/// </summary>
internal static class FormCatalogDeletionPolicy
{
    public static Task<bool> CanReadPersonAttributesAsync(Guid actor, FormCatalogAccessGuard accessGuard, CancellationToken ct) =>
        CanReadPersonAttributesCoreAsync(actor, accessGuard, ct);

    public static FormCatalogDeletionResponse? Describe(
        string kind,
        BusinessFormCatalogProposalState? proposalState,
        long revision,
        int? itemsCount,
        IEnumerable<FormCatalogUsageRow> rows,
        string culture,
        bool canReadForms,
        bool canReadRecords,
        bool canReadPersonAttributes)
    {
        if (kind == FormCatalogKindPolicy.External
            || proposalState is BusinessFormCatalogProposalState.Pending or BusinessFormCatalogProposalState.Discarded)
        {
            return null;
        }

        int? totalItems = kind == "Manual" ? itemsCount ?? 0 : null;
        return DescribeDeletable(revision, totalItems, rows, culture, canReadForms, canReadRecords, canReadPersonAttributes);
    }

    public static FormCatalogDeletionResponse DescribeDeletable(
        long revision,
        int? totalItemsCount,
        IEnumerable<FormCatalogUsageRow> rows,
        string culture,
        bool canReadForms,
        bool canReadRecords,
        bool canReadPersonAttributes)
    {
        var uses = MapUses(rows, culture, canReadForms, canReadRecords, canReadPersonAttributes);
        return new(uses.Length == 0, revision, totalItemsCount, uses);
    }

    public static FormCatalogDeletionUseResponse[] MapUses(
        IEnumerable<FormCatalogUsageRow> rows,
        string culture,
        bool canReadForms,
        bool canReadRecords,
        bool canReadPersonAttributes) =>
        rows.Select(row => MapUse(row, culture, canReadForms, canReadRecords, canReadPersonAttributes)).ToArray();

    public static Error InUseError(IReadOnlyList<FormCatalogDeletionUseResponse> uses) =>
        FormCatalogErrors.FieldDetails(FormCatalogErrors.InUse, new Dictionary<string, object?> { ["uses"] = uses });

    private static FormCatalogDeletionUseResponse MapUse(
        FormCatalogUsageRow row,
        string culture,
        bool canReadForms,
        bool canReadRecords,
        bool canReadPersonAttributes) => row.Kind switch
    {
        "forms" => new("forms", canReadForms ? LocalizedName(row.NameJson, culture) : null, row.Count)
        {
            VersionCount = canReadForms ? row.VersionCount : null,
            ResponseCount = canReadForms && canReadRecords ? row.ResponseCount : null,
        },
        "records" => new("records", canReadForms ? LocalizedName(row.NameJson, culture) : null,
            canReadForms && canReadRecords ? row.Count : 1),
        "rules" or "suggestions" => new(row.Kind, canReadForms ? LocalizedName(row.NameJson, culture) : null, row.Count),
        "catalogs" => new("catalogs", LocalizedName(row.NameJson, culture), row.Count),
        "people" => new("people", canReadPersonAttributes ? LocalizedName(row.NameJson, culture) : null, row.Count),
        _ => new(row.Kind, null, row.Count),
    };

    private static string? LocalizedName(string? nameJson, string culture)
    {
        if (string.IsNullOrWhiteSpace(nameJson)) return null;
        var texts = JsonSerializer.Deserialize<Dictionary<string, string>>(nameJson, JsonSerializerOptions.Web);
        if (texts is null || texts.Count == 0) return null;
        var text = FormRecordPresentationPolicy.Text(texts, culture);
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    private static async Task<bool> CanReadPersonAttributesCoreAsync(Guid actor, FormCatalogAccessGuard accessGuard, CancellationToken ct) =>
        await accessGuard.HasPermissionAsync(actor, BusinessFormsPermissions.PersonDataManage, ct)
        || await accessGuard.HasPermissionAsync(actor, Permissions.Users.Manage, ct)
        || await accessGuard.HasPermissionAsync(actor, BusinessFormsPermissions.Manage, ct);
}
