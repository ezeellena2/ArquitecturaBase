using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

/// <summary>The production connector outside Development, with one tunnel port allowed and its own key ring.</summary>
internal sealed class ExternalDatabaseProbe
{
    private readonly ExternalDatabasesKeyRing passwords = new(Options.Create(new ExternalDatabasesSecretProtectionOptions
    {
        InstallationId = "external-database-tests",
        ActiveKeyId = "test",
        Keys = new() { ["test"] = Convert.ToBase64String(new byte[32]) },
    }));

    private readonly SqlClientExternalDatabaseConnector connector;

    public ExternalDatabaseProbe(int tunnelPort)
    {
        var environment = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Testing" }).Environment;
        var destinations = new ExternalDatabaseTargetPolicy(
            Options.Create(new ExternalDatabaseTargetOptions { AllowedLocalTunnelPortRange = $"{tunnelPort}-{tunnelPort}" }),
            new ConfigurationBuilder().Build(), environment);
        connector = new SqlClientExternalDatabaseConnector(destinations, passwords);
    }

    public IExternalQuerySession CreateSession() => new SqlClientExternalQuerySession(connector);

    public FakeLogCollector Logs { get; } = new();

    public SqlClientExternalDataSession CreateDataSession() =>
        new SqlClientExternalDataSession(connector, TimeProvider.System, new FakeLogger<SqlClientExternalDataSession>(Logs));

    public ExternalDatabaseTestRow Snapshot(ExternalDatabaseTarget target, ExternalDatabaseServerCertificate? serverCertificate,
        string password)
    {
        var id = Guid.CreateVersion7();
        return new ExternalDatabaseTestRow(id, target, serverCertificate, passwords.Protect(id, password), 1);
    }

    public Task<Result> TestAsync(ExternalDatabaseTarget target, ExternalDatabaseServerCertificate? serverCertificate, string password,
        CancellationToken cancellationToken) =>
        connector.TestAsync(Snapshot(target, serverCertificate, password), cancellationToken);
}
