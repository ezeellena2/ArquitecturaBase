using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Domain.Modules.Harbor;

namespace ArquitecturaBase.Application.Modules.Harbor.Channels;

internal sealed class HarborPermissionCatalogSource : IPermissionCatalogSource
{
    public IReadOnlyCollection<string> Codes => HarborPermissions.All;
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => HarborPermissions.Includes;
    public string Area(string area) => HarborTexts.Get("Area." + area);
    public string Name(string code) => HarborTexts.Get("Permission." + code);
    public string Description(string code) => HarborTexts.Get("PermissionDescription." + code);
}
