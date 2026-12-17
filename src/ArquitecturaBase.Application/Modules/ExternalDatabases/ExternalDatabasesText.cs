using System.Globalization;
using System.Resources;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases;

internal static class ExternalDatabasesText
{
    private static readonly ResourceManager permissions =
        new("ArquitecturaBase.Application.Modules.ExternalDatabases.Resources.Permissions", typeof(ExternalDatabasesText).Assembly);

    internal static string Get(string key) => permissions.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException("The external database module text is missing.");
}
