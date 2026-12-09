using System.Globalization;

namespace ArquitecturaBase.Application.Common;

/// <summary>Isolates a shared cache factory from the culture and request data of its caller.</summary>
public static class CacheFactoryScope
{
    private static readonly AsyncLocal<bool> Ambient = new();

    public static bool IsActive => Ambient.Value;

    public static IDisposable Enter()
    {
        var scope = new Scope(Ambient.Value, CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        Ambient.Value = true;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        return scope;
    }

    private sealed class Scope(bool previouslyActive, CultureInfo culture, CultureInfo uiCulture) : IDisposable
    {
        public void Dispose()
        {
            Ambient.Value = previouslyActive;
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }
}
