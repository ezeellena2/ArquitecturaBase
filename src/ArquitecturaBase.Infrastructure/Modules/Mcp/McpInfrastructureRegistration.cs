using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Persistence;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Readers;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Persistence.Repositories;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Security;
using ArquitecturaBase.Infrastructure.Modules.Mcp.Transport;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Infrastructure.Modules.Mcp;

public static class McpInfrastructureRegistration
{
    public const string ClientName = "McpStreamableHttp";
    public const string ManagementClientName = "McpLocalManagement";

    public static IServiceCollection AddMcpInfrastructure(this IServiceCollection services)
    {
        services.AddOptions<McpSecretProtectionOptions>().BindConfiguration("Mcp:SecretProtection")
            .Validate(settings => settings.IsValid(), "Configure a separate external key ring for MCP credentials.").ValidateOnStart();
        services.TryAddSingleton<McpKeyRing>();
        services.TryAddSingleton<IMcpSecretProtector>(provider => provider.GetRequiredService<McpKeyRing>());
        services.TryAddSingleton<IMcpClient, StreamableHttpMcpClient>();
        services.TryAddSingleton<IMcpManagementClient, McpManagementClient>();
        services.TryAddScoped<IMcpRepository, McpRepository>();
        services.TryAddScoped<IMcpReader, McpReader>();
        services.AddHttpClient(ClientName, static client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(McpAddressPolicy.CreateHandler).RemoveAllLoggers();
        services.AddHttpClient(ManagementClientName, static client => client.Timeout = Timeout.InfiniteTimeSpan)
            .ConfigurePrimaryHttpMessageHandler(McpManagementClient.CreateHandler).RemoveAllLoggers();
        return services;
    }
}
