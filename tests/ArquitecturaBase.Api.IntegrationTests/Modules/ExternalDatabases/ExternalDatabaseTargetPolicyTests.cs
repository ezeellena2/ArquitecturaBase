using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class ExternalDatabaseTargetPolicyTests
{
    [Theory]
    [InlineData("appdb", "Host=localhost;Port=14330;Database=integration")]
    [InlineData("cache", "localhost:14330,abortConnect=false")]
    public async Task A_tunnel_address_cannot_alias_an_internal_service_on_the_same_port(string connectionName, string connection)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { [$"ConnectionStrings:{connectionName}"] = connection }).Build();
        var policy = new ExternalDatabaseTargetPolicy(Options.Create(new ExternalDatabaseTargetOptions()),
            configuration, Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" }).Environment);
        var target = new ExternalDatabaseTarget("127.0.0.1", 14330, "erp", "reader",
            ExternalDatabaseTlsMode.Mandatory, null, 10);
        var cancellationToken = TestContext.Current.CancellationToken;

        Assert.Equal(ExternalDatabaseErrors.DestinationNotAllowed, (await policy.ValidateAsync(target, cancellationToken)).Error);
        Assert.True((await policy.ValidateAsync(target with { Port = 14331 }, cancellationToken)).IsSuccess);
    }
}
