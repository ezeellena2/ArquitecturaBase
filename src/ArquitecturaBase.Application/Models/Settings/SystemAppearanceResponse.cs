using ArquitecturaBase.Domain.Settings;

namespace ArquitecturaBase.Application.Models.Settings;

/// <summary>The five colors, the font and the own piece colors (ME10). The menu accent is always the effective one: without a
/// saved accent, the derived.</summary>
public sealed record SystemAppearanceResponse(string PrimaryColor, string MenuColor, string HeaderColor, string AlternateRowColor,
    string MenuAccentColor, string Font, IReadOnlyDictionary<string, string> Overrides)
{
    public static SystemAppearanceResponse Defaults { get; } = new(AppearancePalette.InitialPrimaryColor,
        AppearancePalette.InitialMenuColor, AppearancePalette.InitialHeaderColor, AppearancePalette.InitialAlternateRowColor,
        AppearancePalette.InitialMenuAccentColor, AppearanceFont.Initial, new Dictionary<string, string>(StringComparer.Ordinal));

    /// <summary>With the accent resolved: the saved one, or the one derived from the menu.</summary>
    public static SystemAppearanceResponse Of(string primary, string menu, string header, string alternate, string? accent, string font,
        IReadOnlyDictionary<string, string> overrides) =>
        new(primary, menu, header, alternate, accent ?? AppearancePalette.DeriveMenuAccent(menu), font, overrides);
}
