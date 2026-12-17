using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public sealed record McpParameter(string Name, McpParameterType Type, bool Required, IReadOnlyList<string> Options)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<McpParameter>? Properties { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public McpParameter? Items { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MinItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxItems { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Minimum { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Maximum { get; init; }
}

public sealed class McpToolSchema
{
    private const int MaximumParameters = 24;
    private const int MaximumOptions = 16;
    private const int MaximumTextLength = 2048;
    private const int MaximumDepth = 5;
    private const int MaximumItems = 64;
    private static readonly HashSet<string> Metadata = new(StringComparer.Ordinal)
        { "type", "title", "description", "default", "examples", "deprecated" };

    private McpToolSchema(IReadOnlyList<McpParameter> parameters)
    {
        Parameters = parameters;
        InputSchemaJson = JsonSerializer.Serialize(ObjectDefinition(parameters));
        Sha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(InputSchemaJson))).ToLowerInvariant();
    }

    public IReadOnlyList<McpParameter> Parameters { get; }
    public string InputSchemaJson { get; }
    public string Sha256 { get; }

    public static McpToolSchema? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 12 });
            return Parse(document.RootElement);
        }
        catch (JsonException) { return null; }
    }

    public static McpToolSchema? Parse(JsonElement root)
    {
        var fields = ReadObject(root, 0);
        return fields is null ? null : new McpToolSchema(fields);
    }

    private static List<McpParameter>? ReadObject(JsonElement root, int depth)
    {
        if (!UniqueObject(root) || !root.TryGetProperty("type", out var type) || !StringEquals(type, "object") ||
            root.EnumerateObject().Any(field => !Metadata.Contains(field.Name) &&
                field.Name is not ("properties" or "required" or "additionalProperties") &&
                !(depth == 0 && field.Name is "$schema" or "$id")) ||
            (root.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind != JsonValueKind.False))
        {
            return null;
        }

        var required = ReadRequired(root);
        if (required is null)
        {
            return null;
        }

        if (!root.TryGetProperty("properties", out var properties))
        {
            return depth == 0 && required.Count == 0 ? [] : null;
        }

        if (!UniqueObject(properties) || properties.GetPropertyCount() > MaximumParameters)
        {
            return null;
        }

        var parameters = new List<McpParameter>();
        foreach (var property in properties.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            if (!Identifier(property.Name) ||
                ReadParameter(property.Name, property.Value, required.Remove(property.Name), depth + 1) is not { } parameter)
            {
                return null;
            }
            parameters.Add(parameter);
        }

        return required.Count == 0 ? parameters : null;
    }

    private static McpParameter? ReadParameter(string name, JsonElement field, bool required, int depth)
    {
        if (depth > MaximumDepth || !UniqueObject(field) || !field.TryGetProperty("type", out var valueType) ||
            ReadType(valueType) is not { } type)
        {
            return null;
        }

        if (type == McpParameterType.Structure)
        {
            return ReadObject(field, depth) is { } properties
                ? new McpParameter(name, type, required, []) { Properties = properties } : null;
        }

        if (type == McpParameterType.Sequence)
        {
            if (field.EnumerateObject().Any(p => !Metadata.Contains(p.Name) && p.Name is not ("items" or "minItems" or "maxItems")) ||
                !field.TryGetProperty("items", out var items) || ReadParameter("", items, false, depth + 1) is not { } element ||
                ReadItemCount(field, "minItems", 0) is not { } min || ReadItemCount(field, "maxItems", MaximumItems) is not { } max ||
                min > Math.Min(max, MaximumItems))
            {
                return null;
            }

            return new McpParameter(name, type, required, []) { Items = element, MinItems = min, MaxItems = Math.Min(max, MaximumItems) };
        }

        var numeric = type is McpParameterType.Number or McpParameterType.WholeNumber;
        if (field.EnumerateObject().Any(p => !Metadata.Contains(p.Name) && p.Name != "enum" &&
                !(numeric && p.Name is "minimum" or "maximum")) ||
            !ReadLimit(field, "minimum", out var lower) || !ReadLimit(field, "maximum", out var upper) || lower > upper ||
            ReadOptions(field, type) is not { } options)
        {
            return null;
        }
        return new McpParameter(name, type, required, options) { Minimum = lower, Maximum = upper };
    }

    private static int? ReadItemCount(JsonElement field, string key, int fallback) =>
        !field.TryGetProperty(key, out var raw) ? fallback :
        raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out var count) && count >= 0 ? count : null;

    private static bool ReadLimit(JsonElement field, string key, out decimal? limit)
    {
        limit = null;
        if (!field.TryGetProperty(key, out var raw)) return true;
        if (raw.ValueKind != JsonValueKind.Number || !raw.TryGetDecimal(out var number)) return false;
        limit = number;
        return true;
    }

    public bool Accepts(string json) => NormalizeArguments(json) is not null;

    public string? NormalizeArguments(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = MaximumDepth + 1 });
            return NormalizeObject(document.RootElement, Parameters) is { } values ? JsonSerializer.Serialize(values) : null;
        }
        catch (JsonException) { return null; }
    }

    private static Dictionary<string, object>? NormalizeObject(JsonElement root, IReadOnlyList<McpParameter> parameters)
    {
        if (root.ValueKind != JsonValueKind.Object || root.GetPropertyCount() > parameters.Count) return null;
        var values = new Dictionary<string, object>(StringComparer.Ordinal);
        foreach (var value in root.EnumerateObject())
        {
            var parameter = parameters.FirstOrDefault(candidate => candidate.Name == value.Name);
            if (parameter is null || NormalizeValue(value.Value, parameter) is not { } normalized ||
                !values.TryAdd(value.Name, normalized))
            {
                return null;
            }
        }
        return parameters.All(parameter => !parameter.Required || values.ContainsKey(parameter.Name)) ? values : null;
    }

    private static object? NormalizeValue(JsonElement raw, McpParameter parameter)
    {
        if (parameter.Properties is { } properties) return NormalizeObject(raw, properties);
        if (parameter.Items is { } items)
        {
            if (raw.ValueKind != JsonValueKind.Array || raw.GetArrayLength() < parameter.MinItems ||
                raw.GetArrayLength() > parameter.MaxItems) return null;
            var list = new List<object>();
            foreach (var item in raw.EnumerateArray())
            {
                if (NormalizeValue(item, items) is not { } normalized) return null;
                list.Add(normalized);
            }
            return list;
        }

        if (CanonicalValue(raw, parameter.Type) is not { } value ||
            (parameter.Options.Count != 0 && !parameter.Options.Contains(value, StringComparer.Ordinal))) return null;
        if (parameter.Type == McpParameterType.Text) return value;
        if (parameter.Type == McpParameterType.Boolean) return raw.GetBoolean();
        var number = raw.GetDecimal();
        return number < parameter.Minimum || number > parameter.Maximum ? null : JsonSerializer.Deserialize<JsonElement>(value);
    }

    public static bool Identifier(string name) => name.Length is >= 1 and <= 128 &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');

    private static bool UniqueObject(JsonElement value) => value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() == value.GetPropertyCount();

    private static bool StringEquals(JsonElement element, string expected) =>
        element.ValueKind == JsonValueKind.String && element.GetString() == expected;

    private static McpParameterType? ReadType(JsonElement element) =>
        element.ValueKind != JsonValueKind.String ? null : element.GetString() switch
        {
            "string" => McpParameterType.Text,
            "number" => McpParameterType.Number,
            "integer" => McpParameterType.WholeNumber,
            "boolean" => McpParameterType.Boolean,
            "object" => McpParameterType.Structure,
            "array" => McpParameterType.Sequence,
            _ => null,
        };

    private static HashSet<string>? ReadRequired(JsonElement root)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("required", out var required))
        {
            return names;
        }

        if (required.ValueKind != JsonValueKind.Array || required.GetArrayLength() > MaximumParameters)
        {
            return null;
        }

        foreach (var name in required.EnumerateArray())
        {
            if (name.ValueKind != JsonValueKind.String || !names.Add(name.GetString()!))
            {
                return null;
            }
        }

        return names;
    }

    private static string[]? ReadOptions(JsonElement field, McpParameterType type)
    {
        if (!field.TryGetProperty("enum", out var options))
        {
            return [];
        }

        if (options.ValueKind != JsonValueKind.Array || options.GetArrayLength() is < 1 or > MaximumOptions)
        {
            return null;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var option in options.EnumerateArray())
        {
            if (CanonicalValue(option, type) is not { Length: <= 120 } normal || !seen.Add(normal))
            {
                return null;
            }
        }

        return [.. seen.Order(StringComparer.Ordinal)];
    }

    private static string? CanonicalValue(JsonElement raw, McpParameterType type)
    {
        if (type == McpParameterType.Text)
        {
            return raw.ValueKind == JsonValueKind.String && raw.GetString() is { Length: <= MaximumTextLength } value
                && !value.Any(char.IsControl) ? value : null;
        }

        if (type == McpParameterType.Boolean)
        {
            return raw.ValueKind is JsonValueKind.True or JsonValueKind.False ? raw.GetRawText() : null;
        }

        return raw.ValueKind == JsonValueKind.Number && raw.TryGetDecimal(out var number) &&
            (type != McpParameterType.WholeNumber || number == decimal.Truncate(number))
            ? number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture)
            : null;
    }

    private static object ObjectDefinition(IReadOnlyList<McpParameter> parameters) => new
    {
        type = "object",
        properties = parameters.ToDictionary(parameter => parameter.Name, ParameterDefinition, StringComparer.Ordinal),
        required = parameters.Where(parameter => parameter.Required).Select(parameter => parameter.Name),
        additionalProperties = false,
    };

    private static object ParameterDefinition(McpParameter parameter)
    {
        if (parameter.Properties is { } properties) return ObjectDefinition(properties);
        if (parameter.Items is { } items)
        {
            return new { type = "array", items = ParameterDefinition(items), minItems = parameter.MinItems, maxItems = parameter.MaxItems };
        }
        var type = parameter.Type switch
        {
            McpParameterType.Text => "string",
            McpParameterType.WholeNumber => "integer",
            McpParameterType.Number => "number",
            _ => "boolean",
        };
        var definition = new Dictionary<string, object> { ["type"] = type };
        if (parameter.Options.Count != 0)
        {
            definition["enum"] = parameter.Type == McpParameterType.Text ? parameter.Options
                : parameter.Options.Select(option => JsonSerializer.Deserialize<JsonElement>(option)).ToArray();
        }

        if (parameter.Minimum is { } min) definition["minimum"] = CanonicalLimit(min);
        if (parameter.Maximum is { } max) definition["maximum"] = CanonicalLimit(max);
        return definition;

        static JsonElement CanonicalLimit(decimal value) =>
            JsonSerializer.Deserialize<JsonElement>(value.ToString("G29", System.Globalization.CultureInfo.InvariantCulture));
    }
}
