namespace ArquitecturaBase.Application.Models.Settings;

/// <summary>The five colors, the font and the own color of each piece (ME10), always together (ME3-B, ME4). Without
/// <paramref name="Overrides"/> every piece is automatic.</summary>
public sealed record SystemAppearanceRequest(string PrimaryColor, string MenuColor, string HeaderColor, string AlternateRowColor,
    string MenuAccentColor, string Font, IReadOnlyDictionary<string, string>? Overrides = null);
