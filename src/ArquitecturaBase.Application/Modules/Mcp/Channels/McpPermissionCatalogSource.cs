using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Domain.Modules.Mcp;

namespace ArquitecturaBase.Application.Modules.Mcp.Channels;

internal sealed class McpPermissionCatalogSource : IPermissionCatalogSource
{
    public IReadOnlyCollection<string> Codes => McpPermissions.All;
    public IReadOnlyDictionary<string, IReadOnlyCollection<string>> Includes => McpPermissions.Includes;
    public string Area(string area) => McpTexts.Get("Area." + area);
    public string Name(string code) => McpTexts.Get("Permission." + code);
    public string Description(string code) => McpTexts.Get("PermissionDescription." + code);
}

internal sealed class McpClientCapabilitySource : IClientCapabilitySource
{
    public IReadOnlyCollection<string> InstalledFeatures => ["mcp"];
}
