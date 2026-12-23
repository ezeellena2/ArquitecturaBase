using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Domain.Modules.Lighthouse;

namespace ArquitecturaBase.Application.Modules.Lighthouse.Channels;

internal sealed class LighthousePermissionCatalogSource : IPermissionCatalogSource
{
    public IReadOnlyCollection<string> Codes => LighthousePermissions.All;
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => LighthousePermissions.Includes;
    public string Area(string area) => LighthouseTexts.Get("Area." + area);
    public string Name(string code) => LighthouseTexts.Get("Permission." + code);
    public string Description(string code) => LighthouseTexts.Get("PermissionDescription." + code);
}
