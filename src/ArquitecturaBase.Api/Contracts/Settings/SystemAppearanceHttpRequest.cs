using System.Text.Json.Serialization;

namespace ArquitecturaBase.Api.Contracts.Settings;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SystemAppearanceHttpRequest
{
    public required string PrimaryColor { get; init; }
    public required string MenuColor { get; init; }
    public required string HeaderColor { get; init; }
    public required string AlternateRowColor { get; init; }
    public required string MenuAccentColor { get; init; }
    public required string Font { get; init; }

    /// <summary>ME10: the own color of each piece, by its key; an empty object leaves every piece automatic.</summary>
    public required IReadOnlyDictionary<string, string> Overrides { get; init; }
}
