using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using DotNet.Testcontainers.Builders;
using Microsoft.Data.SqlClient;

namespace ArquitecturaBase.Api.IntegrationTests.Modules.ExternalDatabases;

public sealed class ExternalDatabaseSqlServerTests
{
    // Disposable credentials for a container isolated to this test.
    private const string OwnerPassword = "SqlServer2022!Integration";
    private const string ProbePassword = "ExternalDatabase2022!Integration";
    private const string DatabaseName = "external_databases_test";

    // Each one reads the test database like stage3_reader and has one more grant that writes or hands out permissions.
    private static readonly string[] writers =
    [
        "stage3_database_writer", "stage3_object_writer", "stage3_executor", "stage3_db_owner", "stage3_impersonator",
        "stage3_backup", "stage3_role_admin", "stage3_application_role_admin", "stage3_server_role_admin",
        "stage3_other_database_writer", "stage3_agent_user", "stage3_sender", "stage3_receiver",
    ];

    [Fact]
    public async Task Sql_server_accepts_only_a_reader_without_writes_on_the_server_its_databases_or_linked_servers()
    {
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
        await ExecuteAsync(owner, "CREATE DATABASE external_databases_test; CREATE DATABASE external_databases_other;", cancellationToken);
        await ExecuteAsync(owner, $"""
            DECLARE @login sysname;
            DECLARE logins CURSOR LOCAL FAST_FORWARD FOR
                SELECT value FROM STRING_SPLIT(N'stage3_reader,stage3_connect_only,stage3_linked,stage3_hidden_writer,{string.Join(',', writers)}', N',');
            OPEN logins;
            FETCH NEXT FROM logins INTO @login;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                EXEC (N'CREATE LOGIN ' + @login + N' WITH PASSWORD = ''{ProbePassword}'';');
                FETCH NEXT FROM logins INTO @login;
            END;
            GRANT IMPERSONATE ON LOGIN::stage3_database_writer TO stage3_impersonator;
            CREATE SERVER ROLE stage3_operators;
            GRANT ALTER ON SERVER ROLE::stage3_operators TO stage3_server_role_admin;
            DENY VIEW ANY DATABASE TO stage3_hidden_writer;
            """, cancellationToken);
        owner.ChangeDatabase("external_databases_other");
        await ExecuteAsync(owner, """
            CREATE USER stage3_other_database_writer FOR LOGIN stage3_other_database_writer;
            ALTER ROLE db_datawriter ADD MEMBER stage3_other_database_writer;
            CREATE USER stage3_hidden_writer FOR LOGIN stage3_hidden_writer;
            ALTER ROLE db_datawriter ADD MEMBER stage3_hidden_writer;
            """, cancellationToken);
        owner.ChangeDatabase("msdb");
        await ExecuteAsync(owner, """
            CREATE USER stage3_agent_user FOR LOGIN stage3_agent_user;
            ALTER ROLE SQLAgentUserRole ADD MEMBER stage3_agent_user;
            """, cancellationToken);
        owner.ChangeDatabase(DatabaseName);
        await ExecuteAsync(owner, "CREATE PROCEDURE dbo.ProbeProcedure AS SELECT 1;", cancellationToken);
        await ExecuteAsync(owner, $"""
            CREATE TABLE dbo.ProbeTable (Id int NOT NULL PRIMARY KEY, Value int NOT NULL);
            CREATE ROLE stage3_writers;
            GRANT INSERT ON dbo.ProbeTable TO stage3_writers;
            CREATE APPLICATION ROLE stage3_reporting WITH PASSWORD = '{OwnerPassword}';
            CREATE QUEUE dbo.ProbeQueue;
            CREATE SERVICE ProbeService ON QUEUE dbo.ProbeQueue ([DEFAULT]);
            DECLARE @login sysname;
            DECLARE readers CURSOR LOCAL FAST_FORWARD FOR
                SELECT value FROM STRING_SPLIT(N'stage3_reader,stage3_linked,stage3_hidden_writer,{string.Join(',', writers)}', N',');
            OPEN readers;
            FETCH NEXT FROM readers INTO @login;
            WHILE @@FETCH_STATUS = 0
            BEGIN
                EXEC (N'CREATE USER ' + @login + N' FOR LOGIN ' + @login + N';
                    ALTER ROLE db_datareader ADD MEMBER ' + @login + N';
                    DENY ALTER, INSERT, UPDATE, DELETE, EXECUTE TO ' + @login + N';');
                FETCH NEXT FROM readers INTO @login;
            END;
            REVOKE INSERT TO stage3_database_writer;
            GRANT INSERT TO stage3_database_writer;
            REVOKE UPDATE TO stage3_object_writer;
            GRANT UPDATE ON dbo.ProbeTable (Value) TO stage3_object_writer;
            REVOKE EXECUTE TO stage3_executor;
            GRANT EXECUTE ON dbo.ProbeProcedure TO stage3_executor;
            ALTER ROLE db_owner ADD MEMBER stage3_db_owner;
            GRANT BACKUP DATABASE TO stage3_backup;
            GRANT ALTER ON ROLE::stage3_writers TO stage3_role_admin;
            GRANT ALTER ON APPLICATION ROLE::stage3_reporting TO stage3_application_role_admin;
            GRANT SEND ON SERVICE::ProbeService TO stage3_sender;
            GRANT RECEIVE ON dbo.ProbeQueue TO stage3_receiver;
            CREATE USER stage3_connect_only FOR LOGIN stage3_connect_only;
            """, cancellationToken);

        var probe = new ExternalDatabaseProbe(port);
        var reader = new ExternalDatabaseTarget("127.0.0.1", port, DatabaseName, "stage3_reader",
            ExternalDatabaseTlsMode.TrustTunnelServerCertificate, null, 10);

        var accepted = await probe.TestAsync(reader, ProbePassword, cancellationToken);
        Assert.True(accepted.IsSuccess, accepted.Error.Code);
        foreach (var principal in writers)
        {
            var result = await probe.TestAsync(reader with { SqlUserName = principal }, ProbePassword, cancellationToken);
            Assert.True(result.Error == ExternalDatabaseErrors.WritePrivilegeDetected, $"{principal}: {result.Error.Code}");
        }

        var connectOnly = await probe.TestAsync(reader with { SqlUserName = "stage3_connect_only" }, ProbePassword, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, connectOnly.Error);
        // Without VIEW ANY DATABASE the login only sees master, tempdb and the tested database, so the others go unchecked.
        var hidden = await probe.TestAsync(reader with { SqlUserName = "stage3_hidden_writer" }, ProbePassword, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, hidden.Error);
        var invalid = await probe.TestAsync(reader, "other-password", cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.AuthenticationFailed, invalid.Error);

        // A linked server takes the login to another server whose permissions this check cannot see.
        owner.ChangeDatabase("master");
        await ExecuteAsync(owner, """
            EXEC sp_addlinkedserver @server = N'stage3_link', @srvproduct = N'', @provider = N'MSOLEDBSQL', @datasrc = N'localhost';
            """, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, (await probe.TestAsync(reader, ProbePassword, cancellationToken)).Error);

        // A reader that sees the mappings and has none still passes. One mapped to a remote login does not.
        await ExecuteAsync(owner, $"""
            EXEC sp_droplinkedsrvlogin @rmtsrvname = N'stage3_link', @locallogin = NULL;
            EXEC sp_addlinkedsrvlogin @rmtsrvname = N'stage3_link', @useself = N'FALSE', @locallogin = N'stage3_linked',
                @rmtuser = N'sa', @rmtpassword = N'{OwnerPassword}';
            GRANT VIEW ANY DEFINITION TO stage3_reader;
            GRANT VIEW ANY DEFINITION TO stage3_linked;
            """, cancellationToken);
        var unmapped = await probe.TestAsync(reader, ProbePassword, cancellationToken);
        Assert.True(unmapped.IsSuccess, unmapped.Error.Code);
        var mapped = await probe.TestAsync(reader with { SqlUserName = "stage3_linked" }, ProbePassword, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, mapped.Error);
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
