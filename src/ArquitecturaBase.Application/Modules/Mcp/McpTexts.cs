using System.Globalization;
using System.Resources;

namespace ArquitecturaBase.Application.Modules.Mcp;

internal static class McpTexts
{
    private static readonly ResourceManager texts =
        new("ArquitecturaBase.Application.Modules.Mcp.Resources.Permissions", typeof(McpTexts).Assembly);

    internal static string Get(string key) => texts.GetString(key, CultureInfo.CurrentUICulture)
        ?? throw new InvalidOperationException("The MCP module text is missing.");
}
