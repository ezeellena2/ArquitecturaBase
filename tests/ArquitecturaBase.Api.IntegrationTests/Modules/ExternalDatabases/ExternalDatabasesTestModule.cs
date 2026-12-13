using ArquitecturaBase.Api.IntegrationTests.Support;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

internal sealed class ExternalDatabasesTestModule : IApiTestModule
{
    public IReadOnlyCollection<string> WholeTables => ["ExternalDatabaseConnections"];

    public IReadOnlyCollection<string> Routes =>
    [
        "GET /api/external-databases",
        "GET /api/external-databases/{id:guid}",
        "POST /api/external-databases",
        "PUT /api/external-databases/{id:guid}",
        "POST /api/external-databases/server-certificate/inspection",
        "POST /api/external-databases/{id:guid}/test",
        "DELETE /api/external-databases/{id:guid}",
    ];

    public void ConfigureSettings(IWebHostBuilder builder) => builder
        .UseSetting("Modules:ExternalDatabases:Enabled", "true")
        .UseSetting("ExternalDatabases:SecretProtection:InstallationId", "external-database-integration")
        .UseSetting("ExternalDatabases:SecretProtection:ActiveKeyId", "test")
        .UseSetting("ExternalDatabases:SecretProtection:Keys:test", ApiFactory.TestHashKey);

    public void ConfigureServices(ApiFactory factory, IServiceCollection services) { }
}
