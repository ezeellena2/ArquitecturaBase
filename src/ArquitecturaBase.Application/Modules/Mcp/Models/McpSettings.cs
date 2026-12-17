namespace ArquitecturaBase.Application.Modules.Mcp.Models;

public sealed class McpSettings
{
    public const int TechnicalToolLimit = 4;
    public const int MaximumDiscoveredTools = 128;
    public int MaxEnabledTools { get; init; } = TechnicalToolLimit;
    public int TimeoutSeconds { get; init; } = 10;
    public McpPublishedSettings Published { get; init; } = new();

    internal bool IsValid() => MaxEnabledTools is >= 1 and <= TechnicalToolLimit && TimeoutSeconds is >= 5 and <= 15;
}
