using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Channels;

internal sealed class ExternalDatabasesPermissionCatalogSource : IPermissionCatalogSource
{
    public IReadOnlyCollection<string> Codes => ExternalDatabasesPermissions.All;
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => ExternalDatabasesPermissions.Includes;
    public string Area(string area) => ExternalDatabasesText.Get("Area." + area);
    public string Name(string code) => ExternalDatabasesText.Get("Permission." + code);
    public string Description(string code) => ExternalDatabasesText.Get("PermissionDescription." + code);
}
