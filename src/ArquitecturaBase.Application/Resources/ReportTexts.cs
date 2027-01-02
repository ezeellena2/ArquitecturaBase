using System.Globalization;
using System.Resources;
using ArquitecturaBase.Application.Common.Formatting;

namespace ArquitecturaBase.Application.Resources;

/// <summary>What the core writes in every report: Reports.resx, in the language of whoever asks.</summary>
internal static class ReportTexts
{
    internal static ResourceManager ResourceManager { get; } = new("ArquitecturaBase.Application.Resources.Reports", typeof(ReportTexts).Assembly);

    public static string Search(string culture) => Get("Search", culture);

    /// <summary>«Datos del 23/12/2026, 8:40».</summary>
    public static string DataFrom(string moment, string culture) => DisplayNumbers.Format(culture, Get("DataFrom", culture), moment);

    /// <summary>The title of the column that says when each row was read from the other system.</summary>
    public static string ReadAt(string culture) => Get("ReadAt", culture);

    public static string Page(int page, int pages, string culture) => DisplayNumbers.Format(culture, Get("Page", culture), page, pages);

    /// <summary>What the row of totals is, with how many records it adds up: «Total (23)».</summary>
    public static string Total(int count, string culture) => DisplayNumbers.Format(culture, Get("Total", culture), count);

    /// <summary>What a chart leaves out: «Otras 4 opciones».</summary>
    public static string OtherOptions(int count, string culture) => DisplayNumbers.Format(culture, Get("OtherOptions", culture), count);

    /// <summary>«y 3 más», after the first names of a long list.</summary>
    public static string More(int count, string culture) => DisplayNumbers.Format(culture, Get("More", culture), count);

    private static string Get(string key, string culture) => ResourceManager.GetString(key, CultureInfo.GetCultureInfo(culture))
        ?? throw new InvalidOperationException($"The report resource '{key}' is missing.");
}
