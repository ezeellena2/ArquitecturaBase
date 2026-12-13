using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.BusinessForms.Models;
using ArquitecturaBase.Domain.Common;
using ArquitecturaBase.Domain.Modules.BusinessForms;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Services;

internal static partial class FormCatalogFieldPolicy
{
    public static Result<JsonElement?> Normalize(BusinessFormCatalogField field, string? input)
    {
        var value = input?.Trim();
        if (string.IsNullOrEmpty(value)) return field.Required ? FormCatalogErrors.FieldValueRequired : Result.Success<JsonElement?>(null);
        object canonical;
        switch (field.Type)
        {
            case "text":
                if (value.Length > (field.MaxLength ?? 300) || !StorableText.IsStorable(value)) return FormCatalogErrors.FieldValueInvalid;
                canonical = value;
                break;
            case "integer":
            case "decimal":
            case "date":
                var normalized = FormCatalogValuePolicy.Normalize(field.Type switch
                {
                    "integer" => BusinessFormCatalogValueType.Integer,
                    "decimal" => BusinessFormCatalogValueType.Decimal,
                    _ => BusinessFormCatalogValueType.Date,
                }, value);
                if (normalized.IsFailure || !InBounds(field, normalized.Value!)) return FormCatalogErrors.FieldValueInvalid;
                canonical = field.Type == "integer" ? long.Parse(normalized.Value!, CultureInfo.InvariantCulture) : normalized.Value!;
                break;
            case "boolean":
                if (value is not ("true" or "false")) return FormCatalogErrors.FieldValueInvalid;
                canonical = value == "true";
                break;
            case "catalog":
                if (!Guid.TryParseExact(value, "D", out var itemId) || itemId == Guid.Empty) return FormCatalogErrors.FieldValueInvalid;
                canonical = itemId.ToString("D");
                break;
            default:
                return FormCatalogErrors.FieldValueInvalid;
        }
        return (JsonElement?)JsonSerializer.SerializeToElement(canonical, JsonSerializerOptions.Web);
    }

    public static Result<JsonElement?> NormalizeImport(BusinessFormCatalogField field, string? input, string culture, bool canonical)
    {
        if (field.Type is "integer" or "decimal" or "date" && !string.IsNullOrWhiteSpace(input))
        {
            var type = field.Type switch { "integer" => BusinessFormCatalogValueType.Integer, "decimal" => BusinessFormCatalogValueType.Decimal, _ => BusinessFormCatalogValueType.Date };
            var normalized = FormCatalogValuePolicy.NormalizeImport(type, input, culture, canonical);
            return normalized.IsFailure ? FormCatalogErrors.FieldValueInvalid : Normalize(field, normalized.Value);
        }
        if (field.Type == "boolean" && !canonical)
            input = input?.Trim().ToLowerInvariant() switch { "sí" or "si" or "yes" or "1" => "true", "no" or "0" => "false", var other => other };
        return Normalize(field, input);
    }

    public static Dictionary<string, JsonElement> ReadValues(string json) =>
        JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("The stored catalog field values are invalid.");

    public static string? Input(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.String => value.GetString(),
        _ => value.GetRawText(),
    };

    // EC-7: whether every stored value stays valid as it is, so a save only checks the options it changes. It does not when a field
    // changes its type, its source or whether it is active, or a rule its values must meet again (required or unique switched on,
    // other bounds, a shorter length): then ValidateItems reviews every option. A bound written differently counts as a change.
    public static bool KeepsStoredValues(IReadOnlyList<BusinessFormCatalogField> stored, IReadOnlyList<FormCatalogFieldSaveRequest?>? inputs)
    {
        if (inputs is null) return true;
        var byId = stored.ToDictionary(field => field.Id);
        return inputs.All(input => input?.Id is not { } id || !byId.TryGetValue(id, out var prior)
            || input.Type == prior.Type && input.SourceCatalogId == prior.SourceCatalogId && input.IsActive == prior.IsActive
                && (!input.Required || prior.Required) && (!input.Unique || prior.Unique) && input.Min == prior.Min && input.Max == prior.Max
                && (input.MaxLength ?? 300) >= (prior.MaxLength ?? 300));
    }

    public static IReadOnlyList<BusinessFormCatalogField> ReadFields(string? json) => json is null ? [] :
        JsonSerializer.Deserialize<BusinessFormCatalogField[]>(json, JsonSerializerOptions.Web)
        ?? throw new InvalidOperationException("The stored catalog fields are invalid.");

    // The control that holds a broken rule, or null: bounds on a type without a range belong to the type, an unreadable bound
    // to its own control, and a minimum above the maximum to the maximum.
    public static string? InvalidRule(BusinessFormCatalogField field)
    {
        if (field.Type is not ("integer" or "decimal" or "date")) return field.Min is null && field.Max is null ? null : "type";
        var withoutBounds = field with { Required = false, Min = null, Max = null };
        if (Unreadable(field.Min)) return "min";
        if (Unreadable(field.Max)) return "max";
        return field.Min is null || field.Max is null || Compare(field.Type, field.Min, field.Max) <= 0 ? null : "max";

        bool Unreadable(string? bound) => bound is not null && Normalize(withoutBounds, bound) is var read && (read.IsFailure || read.Value is null);
    }

    public static BusinessFormCatalogField CanonicalRules(BusinessFormCatalogField field)
    {
        var withoutBounds = field with { Min = null, Max = null, Required = false };
        return field with
        {
            Min = field.Min is null ? null : Input(Normalize(withoutBounds, field.Min).Value!.Value),
            Max = field.Max is null ? null : Input(Normalize(withoutBounds, field.Max).Value!.Value),
        };
    }

    private static bool InBounds(BusinessFormCatalogField field, string value) =>
        (field.Min is null || Compare(field.Type, value, field.Min) >= 0) && (field.Max is null || Compare(field.Type, value, field.Max) <= 0);

    private static int Compare(string type, string left, string right) => type == "date"
        ? string.CompareOrdinal(left, right)
        : decimal.Parse(left, CultureInfo.InvariantCulture).CompareTo(decimal.Parse(right, CultureInfo.InvariantCulture));
}
