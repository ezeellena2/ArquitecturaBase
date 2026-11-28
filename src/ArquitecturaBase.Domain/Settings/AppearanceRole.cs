namespace ArquitecturaBase.Domain.Settings;

/// <summary>Two colors that have to read one over the other, with the WCAG minimum of the pair.</summary>
public sealed record AppearanceContrastPair(string Foreground, string Background, double Minimum);

/// <summary>
/// ME10: the closed list of pieces whose color the administrator may set by hand («Propio»). Without an own color, each piece
/// keeps the one the shared UI derives from the five basic colors («Automático»). The keys are the contract with the front, which
/// maps each one to its CSS variable and shows it in its group.
/// </summary>
public static class AppearanceRole
{
    /// <summary>WCAG AA for normal text.</summary>
    public const double TextContrast = 4.5;

    /// <summary>WCAG AA for the borders that identify a control, the keyboard focus and the marks of a chart.</summary>
    public const double GraphicContrast = 3;

    /// <summary>The page behind most pieces: always white.</summary>
    public const string CanvasColor = "#FFFFFF";

    /// <summary>The colors a pair can name besides the pieces: the five basic ones and the page.</summary>
    public static IReadOnlySet<string> BaseKeys { get; } = new HashSet<string>(StringComparer.Ordinal)
        { "primary", "menu", "header", "alternateRow", "menuAccent", "canvas" };

    public static IReadOnlyList<string> Keys { get; } =
    [
        // Menú y panel
        "menuText", "menuHover", "menuLines", "panelSurface", "panelSelected", "topbarSurface", "topbarText", "topbarLines",
        // Botones y enlaces
        "primaryText", "primaryHover", "secondarySurface", "links", "linksHover", "focus",
        // Campos y filtros
        "fieldSurface", "fieldBorder", "filterSurface", "tag",
        // Tablas, listas y lo elegido
        "headerText", "alternateText", "rowHover", "sectionRow", "sectionText", "selected",
        // Textos, líneas y superficies
        "text", "textMuted", "headings", "lines", "pageHeader", "mutedSurface",
        // Avisos
        "success", "successSoft", "successStrong", "warning", "warningSoft", "warningStrong", "danger", "dangerStrong",
        // Gráficos
        "chart1", "chart2", "chart3", "chart4", "chart5",
        // Chat de WhatsApp
        "chatBackground", "chatIncoming", "chatOutgoing", "chatText", "chatMuted", "chatRead", "chatIncomingBorder",
        "chatOutgoingBorder", "chatDate",
        // Página pública de inicio
        "publicText", "publicMuted", "publicLines", "publicHeader", "publicMeadow", "publicField", "publicFooter", "publicIcon",
    ];

    private static readonly HashSet<string> KeySet = new(Keys, StringComparer.Ordinal);

    /// <summary>Text over its background (4.5:1); the border of a field, the focus and the charts over theirs (3:1).</summary>
    public static IReadOnlyList<AppearanceContrastPair> Pairs { get; } =
    [
        new("menuText", "menu", TextContrast), new("menuText", "menuHover", TextContrast),
        new("text", "panelSurface", TextContrast), new("text", "panelSelected", TextContrast),
        new("topbarText", "topbarSurface", TextContrast),
        new("primaryText", "primary", TextContrast), new("primaryText", "primaryHover", TextContrast),
        new("text", "secondarySurface", TextContrast), new("links", "canvas", TextContrast),
        new("linksHover", "canvas", TextContrast), new("focus", "canvas", GraphicContrast),
        new("text", "fieldSurface", TextContrast), new("fieldBorder", "fieldSurface", GraphicContrast),
        new("text", "filterSurface", TextContrast), new("text", "tag", TextContrast),
        new("headerText", "header", TextContrast), new("alternateText", "alternateRow", TextContrast),
        new("text", "rowHover", TextContrast), new("sectionText", "sectionRow", TextContrast), new("text", "selected", TextContrast),
        new("text", "canvas", TextContrast), new("textMuted", "canvas", TextContrast), new("headings", "canvas", TextContrast),
        new("text", "pageHeader", TextContrast), new("text", "mutedSurface", TextContrast),
        new("success", "canvas", TextContrast), new("successStrong", "successSoft", TextContrast),
        new("warning", "canvas", TextContrast), new("warningStrong", "warningSoft", TextContrast),
        new("danger", "canvas", TextContrast), new("dangerStrong", "canvas", TextContrast),
        new("chart1", "canvas", GraphicContrast), new("chart2", "canvas", GraphicContrast), new("chart3", "canvas", GraphicContrast),
        new("chart4", "canvas", GraphicContrast), new("chart5", "canvas", GraphicContrast),
        new("chatText", "chatIncoming", TextContrast), new("chatText", "chatOutgoing", TextContrast),
        new("chatMuted", "chatIncoming", TextContrast), new("chatMuted", "chatOutgoing", TextContrast),
        new("chatMuted", "chatDate", TextContrast), new("chatRead", "chatOutgoing", GraphicContrast),
        new("publicText", "publicMeadow", TextContrast), new("publicText", "publicFooter", TextContrast),
        new("publicMuted", "canvas", TextContrast), new("publicIcon", "canvas", GraphicContrast),
    ];

    public static bool IsKey(string? key) => key is not null && KeySet.Contains(key);

    /// <summary>Known pieces with well formed colors, and each own color readable where the server knows both sides.</summary>
    public static bool AreValid(AppearancePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        return (palette.Overrides ?? Empty).All(own => IsKey(own.Key) && AppearancePalette.IsValidColor(own.Value))
            && UnreadableKeys(palette).Count == 0;
    }

    /// <summary>
    /// The own pieces that do not read in a pair. The server checks a pair only when it knows both colors without deriving
    /// them (an own color, a basic color or the page) and at least one is own; the screen checks every pair with the colors it
    /// paints. When both sides are own, the text carries the error.
    /// </summary>
    public static IReadOnlyList<string> UnreadableKeys(AppearancePalette palette)
    {
        ArgumentNullException.ThrowIfNull(palette);
        var overrides = palette.Overrides ?? Empty;
        var unreadable = new List<string>();
        foreach (var pair in Pairs)
        {
            var ownForeground = overrides.ContainsKey(pair.Foreground);
            if (!ownForeground && !overrides.ContainsKey(pair.Background)) continue;
            if (Known(palette, overrides, pair.Foreground) is not { } foreground
                || Known(palette, overrides, pair.Background) is not { } background) continue;
            if (AppearancePalette.ContrastRatio(foreground, background) >= pair.Minimum) continue;
            var key = ownForeground ? pair.Foreground : pair.Background;
            if (!unreadable.Contains(key)) unreadable.Add(key);
        }

        return unreadable;
    }

    private static readonly IReadOnlyDictionary<string, string> Empty = new Dictionary<string, string>(StringComparer.Ordinal);

    private static string? Known(AppearancePalette palette, IReadOnlyDictionary<string, string> overrides, string key)
    {
        var color = overrides.TryGetValue(key, out var own) ? own : key switch
        {
            "primary" => palette.PrimaryColor,
            "menu" => palette.MenuColor,
            "header" => palette.HeaderColor,
            "alternateRow" => palette.AlternateRowColor,
            "menuAccent" => palette.MenuAccentColor,
            "canvas" => CanvasColor,
            _ => null,
        };
        return AppearancePalette.IsValidColor(color) ? color : null;
    }
}
