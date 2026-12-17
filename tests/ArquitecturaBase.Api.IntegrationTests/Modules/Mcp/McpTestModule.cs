using ArquitecturaBase.Api.IntegrationTests.Support;
using ArquitecturaBase.Infrastructure.Modules.Mcp;
using McpQualification;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.Mcp;

internal sealed class McpTestModule : IApiTestModule
{
    public IReadOnlyCollection<string> WholeTables => ["McpConnections"];

    public IReadOnlyCollection<string> Routes =>
    [
        "GET /api/mcp/connections",
        "GET /.well-known/oauth-protected-resource/mcp/{resource}",
        "POST /mcp/{resource}",
        "GET /api/mcp/connections/permissions",
        "GET /api/mcp/connections/{id:guid}",
        "POST /api/mcp/connections",
        "PUT /api/mcp/connections/{id:guid}",
        "DELETE /api/mcp/connections/{id:guid}",
        "POST /api/mcp/connections/{id:guid}/discover",
        "PUT /api/mcp/connections/{id:guid}/tools/{toolid:guid}",
    ];

    public void ConfigureSettings(IWebHostBuilder builder) => builder
        .UseSetting("Modules:Mcp:Enabled", "true")
        .UseSetting("Mcp:Published:UserSummary", "true")
        .UseSetting("Mcp:Published:Management:0:Name", "products")
        .UseSetting("Mcp:Published:Management:0:Entity", "Products")
        .UseSetting("Mcp:Published:Management:0:Columns:0", "Name")
        .UseSetting("Mcp:Published:Management:0:Permission", "users.read")
        .UseSetting("Mcp:SecretProtection:InstallationId", "mcp-integration")
        .UseSetting("Mcp:SecretProtection:ActiveKeyId", "test")
        .UseSetting("Mcp:SecretProtection:Keys:test", ApiFactory.TestHashKey);

    public void ConfigureServices(ApiFactory factory, IServiceCollection services)
    {
        services.AddSingleton<McpMockServer>();
        services.AddHttpClient(McpInfrastructureRegistration.ClientName)
            .ConfigurePrimaryHttpMessageHandler(provider => provider.GetRequiredService<McpMockServer>());
    }
}
