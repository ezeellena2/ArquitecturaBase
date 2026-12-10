using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Common.Formatting;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Application.Modules.BusinessForms.Resources;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal static class FormCatalogFieldPresentation
{
    private static readonly string[] SupportedCultures = ["es", "en"];

    public static FormCatalogStoredItemRow[] ToRows(IReadOnlyList<BusinessFormCatalogItem> items) => items.Select(item =>
        new FormCatalogStoredItemRow(item.Id, item.CatalogId, item.Code, item.TextEs, item.TextEn, item.DetailEs, item.DetailEn,
            item.Position, item.IsActive, item.Value, item.FieldValuesJson)).ToArray();

    public static Task<FormCatalogDetailResponse> DescribeAsync(FormCatalogDetailResponse detail, string? fieldsJson,
        string? presentationJson, IReadOnlyList<FormCatalogStoredItemRow> items, IFormCatalogReader reader, bool canReadForms, CancellationToken ct,
        IReadOnlyDictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>>? sourceItems = null) =>
        DescribeAsync(detail, FormCatalogFieldPolicy.ReadFields(fieldsJson), Read(presentationJson), items, reader, canReadForms, ct, sourceItems);

    public static async Task<FormCatalogDetailResponse> DescribeAsync(FormCatalogDetailResponse detail, IReadOnlyList<BusinessFormCatalogField> fields,
        FormCatalogPresentation? presentation, IReadOnlyList<FormCatalogStoredItemRow> items, IFormCatalogReader reader, bool canReadForms, CancellationToken ct,
        IReadOnlyDictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>>? sourceItems = null, FormCatalogDetailSummaryRow? summary = null)
    {
        var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "en" ? "en" : "es";
        var values = items.Select(item => FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson)).ToArray();
        var responses = new List<FormCatalogFieldResponse>();
        var fieldIds = fields.Where(field => field.IsActive).Select(field => field.Id).ToArray();
        var uses = fieldIds.Length == 0 ? [] : await reader.ListFieldUsageAsync(detail.Id, fieldIds, ct);
        var usesByField = uses.ToLookup(use => use.FieldId);
        foreach (var field in fields)
        {
            var usedBy = FormCatalogFieldUsagePolicy.Describe(usesByField[field.Id], canReadForms).ToList();
            if (presentation?.Title.Contains(field.Id.ToString("D")) == true || presentation?.Description.Contains(field.Id.ToString("D")) == true)
                usedBy.Add(new(null, FormRecordPresentationPolicy.Text(detail.Name, culture), null, null, "Catalog"));
            responses.Add(new(field.Id, field.Key, field.Name, field.Type, field.SourceCatalogId, field.Required, field.Unique,
                field.Min, field.Max, field.MaxLength, field.Role, field.Position, field.IsActive,
                summary?.FieldValues.GetValueOrDefault(field.Id) ?? values.Count(value => value.ContainsKey(field.Id.ToString("D"))),
                usedBy));
        }
        var choices = sourceItems is null
            ? await ReferencedChoicesAsync(FieldsForPresentation(presentation, fields), values, reader, ct)
            : sourceItems.Values.SelectMany(options => options).ToDictionary(option => option.Id, option => option.ToLabel());
        return detail with
        {
            Fields = responses, Presentation = presentation,
            PresentationCheck = summary?.PresentationCheck ?? Check(presentation, fields, items, choices, detail.ValueType, Cultures(detail.Name), values),
        };
    }

    public static FormCatalogPresentation? Read(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<FormCatalogPresentation>(json, JsonSerializerOptions.Web);

    public static FormCatalogSummaryReadRequest SummaryRequest(FormCatalogDetailResponse detail, IReadOnlyList<BusinessFormCatalogField> fields,
        FormCatalogPresentation? presentation) => SummaryRequest(detail.ValueType, fields, presentation, Cultures(detail.Name), includeFieldCounts: true);

    public static FormCatalogSummaryReadRequest SummaryRequest(string valueType, IReadOnlyList<BusinessFormCatalogField> fields,
        FormCatalogPresentation? presentation, IReadOnlyList<string> cultures, bool includeFieldCounts = false)
    {
        var languages = cultures.Select(culture =>
        {
            var format = DisplayNumbers.Culture(culture).NumberFormat;
            return new FormCatalogSummaryCulture(culture, format.NumberGroupSeparator, format.NumberDecimalSeparator,
                FormCatalogTexts.Get("Yes", culture), FormCatalogTexts.Get("No", culture));
        }).ToArray();
        var activeFields = fields.Where(field => field.IsActive).ToDictionary(field => field.Id.ToString("D"), StringComparer.Ordinal);
        var parts = presentation is null ? null :
            Parts("title", presentation.Title).Concat(Parts("description", presentation.Description)).OfType<FormCatalogSummaryPart>().ToArray();
        var fieldIds = includeFieldCounts ? fields.Select(field => field.Id).ToArray() : [];
        return new(fieldIds, languages, parts, FormCatalogPresentationPolicy.Separator);

        IEnumerable<FormCatalogSummaryPart?> Parts(string kind, IReadOnlyList<string> keys) => keys.Select((key, position) => key switch
        {
            "text" or "detail" or "code" => new FormCatalogSummaryPart(kind, position, key, key),
            "value" => new FormCatalogSummaryPart(kind, position, key, valueType.ToLowerInvariant()),
            _ => activeFields.TryGetValue(key, out var field)
                ? new FormCatalogSummaryPart(kind, position, key, field.Type, field.SourceCatalogId) : null,
        });
    }

    // The catalog's languages: the original, whose name is required, plus the translation when its name is written.
    public static IReadOnlyList<string> Cultures(IReadOnlyDictionary<string, string> name) =>
        SupportedCultures.Where(culture => !string.IsNullOrWhiteSpace(name.GetValueOrDefault(culture))).ToArray();

    // Counts, in each culture, the active options whose composed title or description exceeds what a channel can show.
    public static FormCatalogPresentationCheckResponse Check(FormCatalogPresentation? presentation, IReadOnlyList<BusinessFormCatalogField> fields,
        IReadOnlyList<FormCatalogStoredItemRow> items, IReadOnlyDictionary<Guid, FormCatalogItemLabelRow> choices, string valueType,
        IReadOnlyList<string> cultures, IReadOnlyList<Dictionary<string, JsonElement>>? values = null)
    {
        var active = items.Select((item, index) => (Item: item, Index: index)).Where(value => value.Item.IsActive)
            .OrderBy(value => value.Item.Position).ThenBy(value => value.Item.Id)
            .Select(value => (value.Item, Values: values?[value.Index] ?? FormCatalogFieldPolicy.ReadValues(value.Item.FieldValuesJson))).ToArray();
        return new(cultures.Select(culture =>
        {
            var shown = active.Select(value => (value.Item.Id, Shown: FormCatalogPresentationPolicy.Compose(presentation,
                Values(value.Item, fields, choices, culture, valueType, value.Values)))).ToArray();
            var titles = shown.Where(option => option.Shown.Title.Length > BusinessFormCatalogItem.MaxTextLength)
                .Select(option => new FormCatalogPresentationExample(option.Id, option.Shown.Title)).ToArray();
            var descriptions = shown.Where(option => option.Shown.Description?.Length > BusinessFormCatalogItem.MaxDetailLength)
                .Select(option => new FormCatalogPresentationExample(option.Id, option.Shown.Title)).ToArray();
            return new FormCatalogPresentationCultureCheckResponse(culture, titles.Length, titles.Take(3).ToArray(),
                descriptions.Length, descriptions.Take(3).ToArray());
        }).ToArray());
    }

    public static BusinessFormCatalogField[] FieldsForPresentation(FormCatalogPresentation? presentation, IReadOnlyList<BusinessFormCatalogField> fields)
    {
        if (presentation is null) return [];
        var selected = presentation.Title.Concat(presentation.Description).ToHashSet(StringComparer.Ordinal);
        return fields.Where(field => selected.Contains(field.Id.ToString("D"))).ToArray();
    }

    public static async Task<IReadOnlyDictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>>> SourcesAsync(
        IReadOnlyList<BusinessFormCatalogField> fields, IFormCatalogReader reader, CancellationToken ct)
    {
        var sources = new Dictionary<Guid, IReadOnlyList<FormCatalogStoredItemRow>>();
        foreach (var sourceId in fields.Where(field => field.IsActive && field.SourceCatalogId is not null).Select(field => field.SourceCatalogId!.Value).Distinct())
            sources.Add(sourceId, await reader.ListAllItemsAsync(sourceId, ct));
        return sources;
    }

    public static async Task<IReadOnlyDictionary<Guid, FormCatalogItemLabelRow>> ReferencedChoicesAsync(
        IReadOnlyList<BusinessFormCatalogField> fields, IReadOnlyList<Dictionary<string, JsonElement>> values,
        IFormCatalogReader reader, CancellationToken ct)
    {
        var sourceFields = fields.Where(field => field is { Type: "catalog", IsActive: true, SourceCatalogId: not null })
            .Select(field => (Key: field.Id.ToString("D"), CatalogId: field.SourceCatalogId!.Value)).ToArray();
        var ids = values.SelectMany(item => sourceFields.Select(field => item.TryGetValue(field.Key, out var stored)
                && Guid.TryParse(FormCatalogFieldPolicy.Input(stored), out var id) ? (Guid?)id : null))
            .OfType<Guid>().Distinct().ToArray();
        if (ids.Length == 0) return ReadOnlyDictionary<Guid, FormCatalogItemLabelRow>.Empty;
        var catalogs = sourceFields.Select(field => field.CatalogId).Distinct().ToArray();
        return (await reader.ListItemLabelsAsync(ids, catalogs, ct)).ToDictionary(option => option.Id);
    }

    public static Dictionary<string, string?> Values(FormCatalogStoredItemRow item, IReadOnlyList<BusinessFormCatalogField> fields,
        IReadOnlyDictionary<Guid, FormCatalogItemLabelRow> choices, string culture, string valueType,
        IReadOnlyDictionary<string, JsonElement>? stored = null)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal)
        {
            ["text"] = item.TextFor(culture),
            ["detail"] = item.DetailFor(culture),
            ["code"] = item.Code,
            ["value"] = Display(valueType.ToLowerInvariant(), item.Value, culture),
        };
        stored ??= FormCatalogFieldPolicy.ReadValues(item.FieldValuesJson);
        foreach (var field in fields.Where(field => field.IsActive))
        {
            var key = field.Id.ToString("D");
            if (!stored.TryGetValue(key, out var raw)) continue;
            var input = FormCatalogFieldPolicy.Input(raw);
            if (field.Type == "catalog")
            {
                var option = Guid.TryParse(input, out var id) ? choices.GetValueOrDefault(id) : null;
                values[key] = option is not null && option.CatalogId == field.SourceCatalogId ? option.TextFor(culture) : null;
            }
            else values[key] = Display(field.Type, input, culture);
        }
        return values;
    }

    // The screen format of a typed value, the same one the front shows (the PDF has its own): grouped numbers, a numeric date and Yes/No.
    private static string? Display(string type, string? value, string culture)
    {
        if (value is null) return null;
        if (type == "boolean") return FormCatalogTexts.Get(value == "true" ? "Yes" : "No", culture);
        if (type == "integer") return DisplayNumbers.Number(long.Parse(value, CultureInfo.InvariantCulture), culture);
        // The canonical decimal has no trailing zeros, so the optional digits keep it exact.
        if (type == "decimal") return DisplayNumbers.Number(decimal.Parse(value, CultureInfo.InvariantCulture), culture);
        if (type == "date") return DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture)
            .ToString(culture == "en" ? "MM/dd/yyyy" : "dd/MM/yyyy", CultureInfo.InvariantCulture);
        return value;
    }
}
