using ArquitecturaBase.Infrastructure.Persistence.Migrations;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Npgsql;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

internal sealed class RabbitScenario : IAsyncDisposable
{
    private readonly string _password = Guid.NewGuid().ToString("N");
    private readonly string _origin = Guid.NewGuid().ToString("N");
    internal IContainer Broker { get; }

    internal RabbitScenario()
    {
        Broker = new ContainerBuilder("rabbitmq:4.4.2")
            .WithEnvironment("RABBITMQ_NODENAME", "rabbit@localhost")
            .WithEnvironment("RABBITMQ_DEFAULT_USER", "test")
            .WithEnvironment("RABBITMQ_DEFAULT_PASS", _password)
            .WithPortBinding(5672, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilMessageIsLogged("Server startup complete"))
            .Build();
    }

    internal void Configure(IWebHostBuilder builder)
    {
        var uri = $"amqp://test:{_password}@{Broker.Hostname}:{Broker.GetMappedPublicPort(5672)}";
        builder.UseSetting("ConnectionStrings:rabbitmq", uri)
            .UseSetting("Messaging:Origin", _origin);
    }

    internal static async Task InstallAsync(string database, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync(ct);
        foreach (var operation in new AddDispatchOutbox().UpOperations.Cast<SqlOperation>())
        {
            await using var command = new NpgsqlCommand(operation.Sql, connection);
            await command.ExecuteNonQueryAsync(ct);
        }
    }

    public ValueTask DisposeAsync() => Broker.DisposeAsync();
}
