using System.Globalization;
using System.Resources;
using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Domain.Modules.Helpdesk;

namespace ArquitecturaBase.Application.Modules.Helpdesk.Channels;

/// <summary>Los permisos de Soporte están en el catálogo mientras el módulo esté instalado, con la conexión prendida o no.</summary>
internal sealed class HelpdeskPermissionCatalogSource : IPermissionCatalogSource
{
    internal static ResourceManager ResourceManager { get; } =
        new("ArquitecturaBase.Application.Modules.Helpdesk.Resources.Permissions", typeof(HelpdeskPermissionCatalogSource).Assembly);

    public IReadOnlyCollection<string> Codes => HelpdeskPermissions.All;

    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => HelpdeskPermissions.Includes;

    public string Area(string area) => Text("Area." + area);

    public string Name(string code) => Text("Permission." + code);

    public string Description(string code) => Text("PermissionDescription." + code);

    private static string Text(string key) => ResourceManager.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException("The module permission text is missing.");
}
