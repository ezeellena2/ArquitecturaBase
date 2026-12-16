using ArquitecturaBase.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Npgsql;
using InfrastructureSetup = ArquitecturaBase.Infrastructure.DependencyInjection;

namespace ArquitecturaBase.Api.IntegrationTests.TestFeatures.Messaging;

/// <summary>Los hosts de migraciones nacen sin modelo. En los demás se arranca el transporte real al disponer del esquema.</summary>
internal sealed class TestDispatchStartup(IConfiguration configuration, RabbitDispatch dispatch) : IHostedLifecycleService
{
    private bool _started;

    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        var target = new NpgsqlConnectionStringBuilder(
            configuration.GetConnectionString(InfrastructureSetup.DatabaseConnectionName));
        var maintenance = new NpgsqlConnectionStringBuilder(target.ConnectionString) { Database = "postgres", Pooling = false };

        await using var connection = new NpgsqlConnection(maintenance.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var exists = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = $1", connection)
        {
            Parameters = { new NpgsqlParameter { Value = target.Database } },
        };
        if (await exists.ExecuteScalarAsync(cancellationToken) is not null)
        {
            return;
        }

        // El nombre sale de NewDatabaseConnectionString: un prefijo del test y un id, sin comillas.
        await using var create = new NpgsqlCommand($"CREATE DATABASE \"{target.Database}\"", connection);
        await create.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (_started) return;
        await using var connection = new NpgsqlConnection(configuration.GetConnectionString(InfrastructureSetup.DatabaseConnectionName));
        await connection.OpenAsync(cancellationToken);
        await using var check = new NpgsqlCommand("SELECT to_regclass('dispatch.installation') IS NOT NULL", connection);
        if (await check.ExecuteScalarAsync(cancellationToken) is true)
        {
            await dispatch.StartAsync(cancellationToken);
            _started = true;
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) =>
        _started ? dispatch.StopAsync(cancellationToken) : Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
