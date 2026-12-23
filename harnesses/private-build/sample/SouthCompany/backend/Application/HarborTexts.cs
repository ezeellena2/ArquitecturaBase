using System.Globalization;
using System.Resources;

namespace ArquitecturaBase.Application.Modules.Harbor;

internal static class HarborTexts
{
    private static readonly ResourceManager Manager =
        new("ArquitecturaBase.Application.Modules.Harbor.Resources.Harbor", typeof(HarborTexts).Assembly);

    public static string Get(string key, string? culture = null) =>
        Manager.GetString(key, culture is null ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(culture))
            ?? throw new InvalidOperationException($"The text {key} is missing.");
}
