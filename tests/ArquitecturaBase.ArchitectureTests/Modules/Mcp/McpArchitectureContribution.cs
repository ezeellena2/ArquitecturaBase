using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.ArchitectureTests.Support;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.ArchitectureTests.Modules.Mcp;

internal sealed class McpArchitectureContribution : IModuleArchitectureContribution
{
    internal const string Source = "ArquitecturaBase.Application.Modules.Mcp.Channels.McpAssistantCapabilitySource";

    public IReadOnlyCollection<string> LockOwners => ["ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Repositories.McpRepository"];
    public IReadOnlyCollection<string> LockPrefixes => ["mcp:"];
    public IReadOnlyCollection<string> BulkUpdateOwners => [];

    // R8 (ResourceLockKeyTests): el catálogo de conexiones y herramientas se revisa entero. Usar una herramienta sólo lo toma para
    // marcarla «a revisar» si cambió, en su propia transacción.
    public IReadOnlyDictionary<string, string> GlobalLocks { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["mcp:catalog"] = "Las conexiones MCP y sus herramientas se revisan juntas: un alta, un cambio o un descubrimiento no se cruza con otro.",
    };

    public IReadOnlyCollection<string> GlobalLockUseCases { get; } =
    [
        .. GlobalLockUse.Of("mcp:catalog", "ArquitecturaBase.Application.Modules.Mcp.", "Channels.McpAssistantCapabilitySource.ExecuteAsync",
            "Services.McpConnectionService.DeleteAsync", "Services.McpConnectionService.DiscoverAsync", "Services.McpConnectionService.SaveAsync",
            "Services.McpConnectionService.SaveToolAsync", "Services.McpToolReviewService.RequireReviewAsync"),
    ];
    public IReadOnlyCollection<string> AdditionalUseCaseEntryPoints =>
        ["ArquitecturaBase.Application.Modules.Mcp.Services.McpToolReviewService"];

    public IReadOnlyCollection<ExternalCapabilityBoundary> ExternalCapabilityBoundaries =>
    [
        new(Source, [typeof(IMcpReader), typeof(IMcpClient), typeof(IMcpToolReviewService), typeof(IPermissionReader), typeof(IOptions<McpSettings>)],
            typeof(IMcpToolReviewService)),
    ];
}

public sealed class McpCapabilityBoundaryTests
{
    [Fact]
    public void The_external_read_ports_only_open_list_read_and_record_schema_drift()
    {
        Assert.Equal(["OpenAsync"], typeof(IMcpClient).GetMethods().Select(method => method.Name));
        Assert.Equal(["ListToolsAsync", "ReadToolAsync"], typeof(IMcpSession).GetMethods()
            .Select(method => method.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["RequireReviewAsync"], typeof(IMcpToolReviewService).GetMethods().Select(method => method.Name));
        var reviewCalls = CallSites.Calls(typeof(IMcpClient).Assembly)
            .Where(call => call.DeclaringType == typeof(IMcpToolReviewService).FullName).ToArray();
        Assert.NotEmpty(reviewCalls);
        Assert.All(reviewCalls, call => Assert.StartsWith(McpArchitectureContribution.Source, call.Owner, StringComparison.Ordinal));
    }
}
