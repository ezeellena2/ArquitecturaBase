using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;
using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class ExternalDatabaseSqlServerTests
{
    // Disposable credentials for a container isolated to this test.
    private const string OwnerPassword = "SqlServer2022!Integration";
    private const string ProbePassword = "ExternalDatabase2022!Integration";
    private const string DatabaseName = "external_databases_test";

    [Fact]
    public async Task Sql_server_accepts_a_reader_and_rejects_effective_database_object_and_role_grants()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("TEST_EXTERNAL_DATABASE_SQL_SERVER") == "true",
            "Set TEST_EXTERNAL_DATABASE_SQL_SERVER=true to run the test with the disposable SQL Server image.");
        var cancellationToken = TestContext.Current.CancellationToken;

        await using var server = new ContainerBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithEnvironment("ACCEPT_EULA", "Y")
            .WithEnvironment("MSSQL_SA_PASSWORD", OwnerPassword)
            .WithPortBinding(1433, assignRandomHostPort: true)
            .WithCreateParameterModifier(parameters =>
            {
                var binding = parameters.HostConfig?.PortBindings?["1433/tcp"][0]
                    ?? throw new InvalidOperationException("The disposable SQL Server must publish its test port.");
                binding.HostIP = "127.0.0.1";
            })
            .WithWaitStrategy(Wait.ForUnixContainer().UntilCommandIsCompleted("bash", "-c",
                "SQLCMDPASSWORD=\"$MSSQL_SA_PASSWORD\" /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -C -l 2 -b -Q 'SELECT 1'"))
            .Build();
        await server.StartAsync(cancellationToken);
        var port = server.GetMappedPublicPort(1433);

        var setup = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:127.0.0.1,{port}",
            InitialCatalog = "master",
            UserID = "sa",
            Password = OwnerPassword,
            TrustServerCertificate = true,
            Pooling = false,
        };
        await using var owner = new SqlConnection(setup.ConnectionString);
        await owner.OpenAsync(cancellationToken);
        await ExecuteAsync(owner, "CREATE DATABASE external_databases_test;", cancellationToken);
        await ExecuteAsync(owner, """
            CREATE LOGIN stage3_reader WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_database_writer WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_object_writer WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_executor WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_db_owner WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_impersonator WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_connect_only WITH PASSWORD = 'ExternalDatabase2022!Integration';
            CREATE LOGIN stage3_backup WITH PASSWORD = 'ExternalDatabase2022!Integration';
            GRANT IMPERSONATE ON LOGIN::stage3_database_writer TO stage3_impersonator;
            """, cancellationToken);
        owner.ChangeDatabase(DatabaseName);
        await ExecuteAsync(owner, "CREATE PROCEDURE dbo.ProbeProcedure AS SELECT 1;", cancellationToken);
        await ExecuteAsync(owner, """
            CREATE TABLE dbo.ProbeTable (Id int NOT NULL PRIMARY KEY, Value int NOT NULL);
            CREATE USER stage3_reader FOR LOGIN stage3_reader;
            ALTER ROLE db_datareader ADD MEMBER stage3_reader;
            DENY ALTER, INSERT, UPDATE, DELETE, EXECUTE TO stage3_reader;
            CREATE USER stage3_database_writer FOR LOGIN stage3_database_writer;
            GRANT INSERT TO stage3_database_writer;
            CREATE USER stage3_object_writer FOR LOGIN stage3_object_writer;
            GRANT UPDATE ON dbo.ProbeTable (Value) TO stage3_object_writer;
            CREATE USER stage3_executor FOR LOGIN stage3_executor;
            GRANT EXECUTE ON dbo.ProbeProcedure TO stage3_executor;
            CREATE USER stage3_db_owner FOR LOGIN stage3_db_owner;
            ALTER ROLE db_owner ADD MEMBER stage3_db_owner;
            CREATE USER stage3_impersonator FOR LOGIN stage3_impersonator;
            CREATE USER stage3_connect_only FOR LOGIN stage3_connect_only;
            CREATE USER stage3_backup FOR LOGIN stage3_backup;
            GRANT BACKUP DATABASE TO stage3_backup;
            """, cancellationToken);

        var ring = new ExternalDatabasesKeyRing(Options.Create(new ExternalDatabasesSecretProtectionOptions
        {
            InstallationId = "sqlserver-container",
            ActiveKeyId = "test",
            Keys = new() { ["test"] = Convert.ToBase64String(new byte[32]) },
        }));
        var destinations = new ExternalDatabaseTargetPolicy(
            Options.Create(new ExternalDatabaseTargetOptions { AllowedLocalTunnelPortRange = $"{port}-{port}" }),
            new ConfigurationBuilder().Build(), Host.CreateApplicationBuilder().Environment);
        var connector = new SqlClientExternalDatabaseConnector(destinations, ring);
        var target = new ExternalDatabaseTarget("127.0.0.1", port, DatabaseName, "stage3_reader",
            ExternalDatabaseTlsMode.TrustTunnelServerCertificate, null, 10);
        var id = Guid.CreateVersion7();
        var snapshot = new ExternalDatabaseTestRow(id, target, ring.Protect(id, ProbePassword), 1);

        var reader = await connector.TestAsync(snapshot, cancellationToken);
        Assert.True(reader.IsSuccess, reader.Error.Code);
        foreach (var principal in new[] { "stage3_database_writer", "stage3_object_writer", "stage3_executor", "stage3_db_owner", "stage3_impersonator", "stage3_backup" })
        {
            var result = await connector.TestAsync(snapshot with { Target = target with { SqlUserName = principal } }, cancellationToken);
            Assert.Equal(ExternalDatabaseErrors.WritePrivilegeDetected, result.Error);
        }

        var connectOnly = await connector.TestAsync(snapshot with { Target = target with { SqlUserName = "stage3_connect_only" } }, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, connectOnly.Error);

        var invalid = await connector.TestAsync(snapshot with { Password = ring.Protect(id, "other-password") }, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.AuthenticationFailed, invalid.Error);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
