using System.Globalization;
using System.Resources;

namespace ArquitecturaBase.Application.Resources;

public static class ConsentTexts
{
    private static readonly ResourceManager Manager = new("ArquitecturaBase.Application.Resources.Consent", typeof(ConsentTexts).Assembly);

    public static string Get(string key) => Manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;
}
