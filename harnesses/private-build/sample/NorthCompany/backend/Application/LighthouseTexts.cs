using System.Globalization;
using System.Resources;

namespace ArquitecturaBase.Application.Modules.Lighthouse;

internal static class LighthouseTexts
{
    private static readonly ResourceManager Manager =
        new("ArquitecturaBase.Application.Modules.Lighthouse.Resources.Lighthouse", typeof(LighthouseTexts).Assembly);

    public static string Get(string key, string? culture = null) =>
        Manager.GetString(key, culture is null ? CultureInfo.CurrentUICulture : CultureInfo.GetCultureInfo(culture))
            ?? throw new InvalidOperationException($"The text {key} is missing.");
}
