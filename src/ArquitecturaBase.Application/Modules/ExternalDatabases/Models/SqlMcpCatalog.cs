using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

/// <summary>Installation-specific projections. Only explicitly published fields may reach a provider.</summary>
public sealed partial class SqlMcpCatalog
{
    public bool Enabled { get; init; }
    public bool PersonalReadsEnabled { get; init; }
    public Guid ConnectionId { get; init; }
    public string Schema { get; init; } = "";
    public string Table { get; init; } = "";
    public string Key { get; init; } = "";
    public string Label { get; init; } = "";
    public string Description { get; init; } = "";
    public Dictionary<string, string> Filters { get; init; } = new(StringComparer.Ordinal);

    public bool IsValid() => !Enabled || ConnectionId != Guid.Empty && Identifier(Schema) &&
        Label.Length is > 0 and <= 80 && !Label.Any(char.IsControl) &&
        Description.Length is >= 10 and <= 300 && !Description.Any(char.IsControl) &&
        (Entities.Count > 0 ? ValidEntities() : ValidCount());

    private bool ValidCount() => Identifier(Table) &&
        Identifier(Key) &&
        Filters.Count is >= 1 and <= 8 && Filters.All(x => Identifier(x.Key) && Identifier(x.Value)) &&
        Filters.Values.Append(Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Filters.Count + 1;

    private static bool Identifier(string value) => value.Length is > 0 and <= 64 && char.IsAsciiLetter(value[0]) &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    public string InputSchema => JsonSerializer.Serialize(new
    {
        type = "object", additionalProperties = false, required = Array.Empty<string>(),
        properties = new { field = new { type = "string", @enum = Filters.Keys }, value = new { type = "integer" } }
    });

    public string Stamp => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
        new { ConnectionId, Schema, Table, Key, Label, Description, Filters, Entities, PersonalReadsEnabled, InputSchema }))));

    public SqlMcpCountRequest? Parse(string json)
    {
        if (!Enabled || Entities.Count != 0 || !IsValid() || json.Length > 512) return null;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 2, AllowDuplicateProperties = false });
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            if (root.GetPropertyCount() == 0) return new(null, null);
            if (root.GetPropertyCount() != 2 || !root.TryGetProperty("field", out var field) ||
                field.ValueKind != JsonValueKind.String || field.GetString() is not { } name || !Filters.ContainsKey(name) ||
                !root.TryGetProperty("value", out var value) || value.ValueKind != JsonValueKind.Number ||
                !value.TryGetInt32(out var code)) return null;
            return new(name, code);
        }
        catch (JsonException) { return null; }
    }

    public override string ToString() => "SqlMcpCatalog { [REDACTED] }";
}

public sealed record SqlMcpCountRequest(string? Field, int? Value)
{
    public override string ToString() => "SqlMcpCountRequest { [REDACTED] }";
}
