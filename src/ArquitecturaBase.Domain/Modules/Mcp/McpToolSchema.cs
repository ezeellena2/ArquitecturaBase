using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArquitecturaBase.Domain.Modules.Mcp;

public sealed record McpParameter(string Name, McpParameterType Type, bool Required, IReadOnlyList<string> Options);

public sealed class McpToolSchema
{
    private const int MaximumParameters = 24;
    private const int MaximumOptions = 16;
    private const int MaximumTextLength = 2048;
    private static readonly HashSet<string> SchemaFields = new(StringComparer.Ordinal)
        { "type", "properties", "required", "additionalProperties", "title", "description", "$schema", "$id" };
    private static readonly HashSet<string> ParameterFields = new(StringComparer.Ordinal)
        { "type", "enum", "title", "description", "default", "examples", "deprecated" };

    private McpToolSchema(IReadOnlyList<McpParameter> parameters)
    {
        Parameters = parameters;
        InputSchemaJson = JsonSerializer.Serialize(new
        {
            type = "object",
            properties = parameters.ToDictionary(parameter => parameter.Name, ParameterDefinition, StringComparer.Ordinal),
            required = parameters.Where(parameter => parameter.Required).Select(parameter => parameter.Name),
            additionalProperties = false,
        });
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
        if (!ValidFields(root, SchemaFields) || !root.TryGetProperty("type", out var type) || !StringEquals(type, "object") ||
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
            return required.Count == 0 ? new McpToolSchema([]) : null;
        }

        if (!UniqueObject(properties) || properties.GetPropertyCount() > MaximumParameters)
        {
            return null;
        }

        var parameters = new List<McpParameter>();
        foreach (var property in properties.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal))
        {
            var definition = property.Value;
            if (!Identifier(property.Name) || !ValidFields(definition, ParameterFields) ||
                !definition.TryGetProperty("type", out var valueType) || ReadType(valueType) is not { } parameterType)
            {
                return null;
            }

            var options = ReadOptions(definition, parameterType);
            if (options is null)
            {
                return null;
            }

            parameters.Add(new McpParameter(property.Name, parameterType, required.Remove(property.Name), options));
        }

        return required.Count == 0 ? new McpToolSchema(parameters) : null;
    }

    public bool Accepts(string json) => NormalizeArguments(json) is not null;

    public string? NormalizeArguments(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 3 });
            var root = document.RootElement;
            if (!UniqueObject(root) || root.GetPropertyCount() > Parameters.Count)
            {
                return null;
            }

            var values = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var value in root.EnumerateObject())
            {
                var parameter = Parameters.FirstOrDefault(candidate => candidate.Name == value.Name);
                if (parameter is null || CanonicalValue(value.Value, parameter.Type) is not { } normalized ||
                    (parameter.Options.Count != 0 && !parameter.Options.Contains(normalized, StringComparer.Ordinal)))
                {
                    return null;
                }

                values.Add(value.Name, parameter.Type == McpParameterType.Text ? value.Value.Clone()
                    : JsonSerializer.Deserialize<JsonElement>(normalized));
            }

            return Parameters.All(parameter => !parameter.Required || values.ContainsKey(parameter.Name))
                ? JsonSerializer.Serialize(values) : null;
        }
        catch (JsonException) { return null; }
    }

    public static bool Identifier(string name) => name.Length is >= 1 and <= 128 &&
        name.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-' or '.');

    private static bool UniqueObject(JsonElement value) => value.ValueKind == JsonValueKind.Object &&
        value.EnumerateObject().Select(property => property.Name).Distinct(StringComparer.Ordinal).Count() == value.GetPropertyCount();

    private static bool ValidFields(JsonElement value, HashSet<string> fields) =>
        UniqueObject(value) && value.EnumerateObject().All(property => fields.Contains(property.Name));

    private static bool StringEquals(JsonElement element, string expected) =>
        element.ValueKind == JsonValueKind.String && element.GetString() == expected;

    private static McpParameterType? ReadType(JsonElement element) =>
        element.ValueKind != JsonValueKind.String ? null : element.GetString() switch
        {
            "string" => McpParameterType.Text,
            "number" => McpParameterType.Number,
            "integer" => McpParameterType.WholeNumber,
            "boolean" => McpParameterType.Boolean,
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

    private static Dictionary<string, object> ParameterDefinition(McpParameter parameter)
    {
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

        return definition;
    }
}
