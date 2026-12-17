using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.Mcp.Channels;
using ArquitecturaBase.Application.Modules.Mcp.Interfaces.Services;
using ArquitecturaBase.Application.Modules.Mcp.Models;
using ArquitecturaBase.Application.Modules.Mcp.Services;
using ArquitecturaBase.Application.Modules.Mcp.Validation;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArquitecturaBase.Application.Modules.Mcp;

public static class McpApplicationRegistration
{
    public static IServiceCollection AddMcpApplication(this IServiceCollection services)
    {
        services.AddOptions<McpSettings>().BindConfiguration("Mcp")
            .Validate(settings => settings.IsValid(), "Configure Mcp with one to four enabled tools and a timeout between five and fifteen seconds.")
            .ValidateOnStart();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPermissionCatalogSource, McpPermissionCatalogSource>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IClientCapabilitySource, McpClientCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IAssistantCapabilitySource, McpAssistantCapabilitySource>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<ListMcpConnectionsRequest>, ListMcpConnectionsRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<SaveMcpConnectionRequest>, SaveMcpConnectionRequestValidator>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IValidator<SaveMcpToolRequest>, SaveMcpToolRequestValidator>());
        services.TryAddScoped<McpDiscoveryPolicy>();
        services.TryAddScoped<IMcpConnectionService, McpConnectionService>();
        services.TryAddScoped<IMcpPublishedReadService, McpPublishedReadService>();
        services.TryAddScoped<IMcpToolReviewService, McpToolReviewService>();
        return services;
    }
}
