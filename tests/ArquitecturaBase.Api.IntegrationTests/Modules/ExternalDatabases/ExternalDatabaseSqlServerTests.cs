using System.Data;
using System.Text;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.ExternalData;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Configurations;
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
        "stage3_other_database_writer", "stage3_agent_user", "stage3_sender", "stage3_receiver", "stage3_tempdb_owner",
        "stage3_tempdb_schema_admin",
    ];

    // The SQL Server of the container runs as mssql (uid 10001). The fixed certificate replaces the self-signed one that
    // SQL Server makes at every start, as the guide asks of the administrator (AB-353).
    private const uint SqlServerUser = 10001;
    private const UnixFileModes OwnerOnly = UnixFileModes.UserRead | UnixFileModes.UserWrite;

    [Fact]
    public async Task Sql_server_accepts_only_a_reader_without_writes_on_the_server_its_databases_or_linked_servers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var (fixedCertificate, fixedKey) = TestServerCertificates.Create();
        using var certificate = fixedCertificate;
        using var key = fixedKey;

        await using var server = new ContainerBuilder("mcr.microsoft.com/mssql/server:2022-latest")
            .WithEnvironment("ACCEPT_EULA", "Y")
            .WithEnvironment("MSSQL_SA_PASSWORD", OwnerPassword)
            .WithResourceMapping(Encoding.ASCII.GetBytes(certificate.ExportCertificatePem()), "/var/opt/mssql/fixed-certificate.pem",
                SqlServerUser, 0, OwnerOnly)
            .WithResourceMapping(Encoding.ASCII.GetBytes(key.ExportPkcs8PrivateKeyPem()), "/var/opt/mssql/fixed-certificate.key",
                SqlServerUser, 0, OwnerOnly)
            .WithResourceMapping(Encoding.ASCII.GetBytes(SqlServerConfiguration), "/var/opt/mssql/mssql.conf", SqlServerUser, 0, OwnerOnly)
            .WithPortBinding(1433, assignRandomHostPort: true)
            .WithCreateParameterModifier(parameters =>
            {
                var binding = parameters.HostConfig?.PortBindings?["1433/tcp"][0]
                    ?? throw new InvalidOperationException("The disposable SQL Server must publish its test port.");
                binding.HostIP = "127.0.0.1";
            })
            .WithWaitStrategy(Wait.ForUnixContainer()
                .UntilInternalTcpPortIsAvailable(1433)
                .UntilCommandIsCompleted("bash", "-c",
                    "SQLCMDPASSWORD=\"$MSSQL_SA_PASSWORD\" /opt/mssql-tools18/bin/sqlcmd -S tcp:127.0.0.1,1433 -U sa -C -l 5 -b -Q " +
                    "\"IF (SELECT COUNT(*) FROM sys.databases WHERE name IN (N'master', N'tempdb', N'model', N'msdb') AND state_desc = N'ONLINE') <> 4 THROW 50000, 'System databases are not online yet.', 1;\""))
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
        await OpenAndCreateDatabasesAsync(owner, cancellationToken);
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
        // In tempdb, a db_owner or ALTER on the schema dbo is enough to put code of dbo there, which writes in msdb and in
        // the databases of sa with cross-database ownership chaining, because tempdb has it on (AB-371).
        owner.ChangeDatabase("tempdb");
        await ExecuteAsync(owner, """
            CREATE USER stage3_tempdb_owner FOR LOGIN stage3_tempdb_owner;
            ALTER ROLE db_owner ADD MEMBER stage3_tempdb_owner;
            CREATE USER stage3_tempdb_schema_admin FOR LOGIN stage3_tempdb_schema_admin;
            GRANT ALTER ON SCHEMA::dbo TO stage3_tempdb_schema_admin;
            """, cancellationToken);
        owner.ChangeDatabase(DatabaseName);
        await ExecuteAsync(owner, "CREATE PROCEDURE dbo.ProbeProcedure AS SELECT 1;", cancellationToken);
        await ExecuteAsync(owner, $"""
            CREATE TABLE dbo.ProbeTable (Id int NOT NULL PRIMARY KEY, Value int NOT NULL, Label nvarchar(max));
            INSERT dbo.ProbeTable SELECT TOP (101) ROW_NUMBER() OVER (ORDER BY object_id), 42, REPLICATE(N'x', 1500) FROM sys.all_objects;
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
            ExternalDatabaseTlsMode.PinnedServerCertificate, null, 10);
        var pinned = TestServerCertificates.Pin(certificate);

        // Another certificate is rejected in the TLS handshake, before the login: not even a wrong password gets there.
        var impostor = await probe.TestAsync(reader, TestServerCertificates.Other(), "other-password", cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ServerCertificateMismatch, impostor.Error);

        var accepted = await probe.TestAsync(reader, pinned, ProbePassword, cancellationToken);
        Assert.True(accepted.IsSuccess, accepted.Error.Code);

        // AB-371: in tempdb, reading the catalog waits for any session that creates a temporary table inside an open
        // transaction (right after startup, a Service Broker task does). The check does not read it, so it does not wait.
        await using (var holder = new SqlConnection(setup.ConnectionString))
        {
            await holder.OpenAsync(cancellationToken);
            holder.ChangeDatabase("tempdb");
            await using var transaction = (SqlTransaction)await holder.BeginTransactionAsync(cancellationToken);
            await using (var create = new SqlCommand("CREATE TABLE #held (Id int NOT NULL);", holder, transaction))
            {
                await create.ExecuteNonQueryAsync(cancellationToken);
            }

            var whileHeld = await probe.TestAsync(reader, pinned, ProbePassword, cancellationToken);
            Assert.True(whileHeld.IsSuccess, whileHeld.Error.Code);
        }

        await VerifyQuerySessionAsync(probe, reader, pinned, cancellationToken);
        await VerifyModuleReadAsync(probe, reader, pinned, setup.ConnectionString, cancellationToken);
        await VerifyModuleConnectionAsync(probe, reader, pinned, owner, cancellationToken);
        foreach (var principal in writers)
        {
            var result = await probe.TestAsync(reader with { SqlUserName = principal }, pinned, ProbePassword, cancellationToken);
            Assert.True(result.Error == ExternalDatabaseErrors.WritePrivilegeDetected, $"{principal}: {result.Error.Code}");
        }

        var connectOnly = await probe.TestAsync(reader with { SqlUserName = "stage3_connect_only" }, pinned, ProbePassword, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, connectOnly.Error);
        // Without VIEW ANY DATABASE the login only sees master, tempdb and the tested database, so the others go unchecked.
        var hidden = await probe.TestAsync(reader with { SqlUserName = "stage3_hidden_writer" }, pinned, ProbePassword, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, hidden.Error);
        var invalid = await probe.TestAsync(reader, pinned, "other-password", cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.AuthenticationFailed, invalid.Error);

        // A linked server takes the login to another server whose permissions this check cannot see.
        owner.ChangeDatabase("master");
        await ExecuteAsync(owner, """
            EXEC sp_addlinkedserver @server = N'stage3_link', @srvproduct = N'', @provider = N'MSOLEDBSQL', @datasrc = N'localhost';
            """, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, (await probe.TestAsync(reader, pinned, ProbePassword, cancellationToken)).Error);

        // A reader that sees the mappings and has none still passes. One mapped to a remote login does not.
        await ExecuteAsync(owner, $"""
            EXEC sp_droplinkedsrvlogin @rmtsrvname = N'stage3_link', @locallogin = NULL;
            EXEC sp_addlinkedsrvlogin @rmtsrvname = N'stage3_link', @useself = N'FALSE', @locallogin = N'stage3_linked',
                @rmtuser = N'sa', @rmtpassword = N'{OwnerPassword}';
            GRANT VIEW ANY DEFINITION TO stage3_reader;
            GRANT VIEW ANY DEFINITION TO stage3_linked;
            """, cancellationToken);
        var unmapped = await probe.TestAsync(reader, pinned, ProbePassword, cancellationToken);
        Assert.True(unmapped.IsSuccess, unmapped.Error.Code);
        var mapped = await probe.TestAsync(reader with { SqlUserName = "stage3_linked" }, pinned, ProbePassword, cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.ReadOnlyNotVerified, mapped.Error);

        // ALTER for public on a table of dbo in tempdb lets any login put a trigger there that writes in msdb (AB-371).
        owner.ChangeDatabase("tempdb");
        await ExecuteAsync(owner, "CREATE TABLE dbo.stage3_shared (Id int NOT NULL); GRANT ALTER ON dbo.stage3_shared TO public;",
            cancellationToken);
        Assert.Equal(ExternalDatabaseErrors.WritePrivilegeDetected, (await probe.TestAsync(reader, pinned, ProbePassword, cancellationToken)).Error);
    }

    private static async Task VerifyQuerySessionAsync(ExternalDatabaseProbe probe, ExternalDatabaseTarget target,
        ExternalDatabaseServerCertificate certificate, CancellationToken cancellationToken)
    {
        var snapshot = probe.Snapshot(target, certificate, ProbePassword);
        var state = new ExternalQueryState();
        const string sql = "SELECT Id, Value, Label FROM dbo.ProbeTable ORDER BY Id";
        var session = probe.CreateSession();
        var changed = snapshot with { ServerCertificate = TestServerCertificates.Other() };
        var unavailable = snapshot with { Id = Guid.CreateVersion7() };
        Assert.Equal(ExternalDatabaseErrors.ServerCertificateMismatch,
            (await session.SearchAsync(changed, state, ["Probe"], cancellationToken)).Error);
        Assert.Equal(ExternalDatabaseErrors.AuthenticationFailed,
            (await session.SearchAsync(unavailable, state, ["Probe"], cancellationToken)).Error);
        Assert.Empty((await session.DescribeAsync(snapshot, state, ["dbo.ProbeTable"], cancellationToken)).Value);
        var names = (await session.SearchAsync(snapshot, state, ["absent", "another", "notfound", "nothing", "x' OR 1=1", "Probe"], cancellationToken)).Value;
        Assert.Equal("dbo.ProbeTable", Assert.Single(names));
        Assert.True((await session.QueryAsync(snapshot, state, sql, cancellationToken)).IsFailure);

        Assert.Equal(ExternalDatabaseErrors.ServerCertificateMismatch,
            (await session.DescribeAsync(changed, state, names, cancellationToken)).Error);
        var fields = (await probe.CreateSession().DescribeAsync(snapshot, state, names, cancellationToken)).Value;
        Assert.Equal("dbo.ProbeTable (Id int, Value int, Label nvarchar)", Assert.Single(fields));
        Assert.True((await session.QueryAsync(snapshot, state, "SELECT Missing FROM dbo.ProbeTable", cancellationToken)).IsFailure);
        Assert.Contains("column", state.RetryHint, StringComparison.Ordinal);
        Assert.Equal(ExternalDatabaseErrors.ServerCertificateMismatch,
            (await session.QueryAsync(changed, state, sql, cancellationToken)).Error);
        Assert.Null(state.RetryHint);
        Assert.Equal(ExternalDatabaseErrors.AuthenticationFailed,
            (await session.QueryAsync(unavailable, state, sql, cancellationToken)).Error);
        Assert.Null(state.RetryHint);
        var empty = (await session.QueryAsync(snapshot, state, "SELECT Id FROM dbo.ProbeTable WHERE 1 = 0", cancellationToken)).Value;
        Assert.Empty(empty.Rows);
        Assert.False(empty.HasMore);
        var result = (await probe.CreateSession().QueryAsync(snapshot, state, sql, cancellationToken)).Value;
        Assert.Equal(["Id", "Value", "Label"], result.Columns);
        Assert.True(result.HasMore);
        Assert.InRange(result.Rows.Count, 1, 100);
        Assert.Equal(result.Rows.Count, result.Rows[^1][0]);
        Assert.Equal(42, result.Rows[0][1]);
        Assert.Equal(new string('x', 1500), result.Rows[0][2]);
        var one = (await session.QueryAsync(snapshot, state, "SELECT TOP (1) Label FROM dbo.ProbeTable", cancellationToken)).Value;
        Assert.False(one.HasMore);
        var narrow = (await session.QueryAsync(snapshot, state, "SELECT Id FROM dbo.ProbeTable ORDER BY Id", cancellationToken)).Value;
        Assert.Equal(101, narrow.Rows.Count);
        Assert.False(narrow.HasMore);
        Assert.True((await session.QueryAsync(snapshot, state, "SELECT TOP (1) CAST(Id AS varbinary(8)) FROM dbo.ProbeTable", cancellationToken)).IsFailure);
    }

    // The query of a module (AB-442): with its values as parameters, whole or not at all, and quiet in the logs.
    private static async Task VerifyModuleReadAsync(ExternalDatabaseProbe probe, ExternalDatabaseTarget target,
        ExternalDatabaseServerCertificate certificate, string ownerConnection, CancellationToken cancellationToken)
    {
        var snapshot = probe.Snapshot(target, certificate, ProbePassword);
        using var session = probe.CreateDataSession();
        async Task<Result<IReadOnlyList<T>>> ReadAsync<T>(string name, string sql, Func<IDataRecord, T> map, int maximumRows = 200,
            Dictionary<string, object>? parameters = null, ExternalDatabaseTestRow? connection = null) =>
            await session.ListAsync(connection ?? snapshot, new(name, sql, maximumRows) { Parameters = parameters ?? [] }, map, cancellationToken);

        var typed = await ReadAsync("probe.types",
            "SELECT Id, CAST(Value AS decimal(9, 2)) / 4, CAST('2026-12-23' AS date), CAST(NULL AS int) FROM dbo.ProbeTable WHERE Id BETWEEN @from AND @to ORDER BY Id",
            record => (Id: record.GetInt32(0), Amount: record.GetDecimal(1), Day: record.GetDateTime(2), Empty: record.IsDBNull(3)),
            parameters: new() { ["@from"] = 2, ["@to"] = 3 });
        Assert.Equal([(2, 10.5m, new DateTime(2026, 12, 23), true), (3, 10.5m, new DateTime(2026, 12, 23), true)], typed.Value);

        // 150 KB, ten times what the assistant takes: nothing is cut. One row less of room and it fails instead of returning a part.
        const string whole = "SELECT Label FROM dbo.ProbeTable";
        var all = await ReadAsync("probe.whole", whole, record => record.GetString(0).Length, maximumRows: 101);
        Assert.Equal((101, 151_500), (all.Value.Count, all.Value.Sum()));
        Assert.Equal(ExternalDataErrors.TooManyRows, (await ReadAsync("probe.short", whole, record => record.GetString(0), maximumRows: 100)).Error);

        Assert.Equal(ExternalDataErrors.Unavailable, (await ReadAsync("probe.renamed", "SELECT Gone FROM dbo.ProbeTable", _ => 0)).Error);
        var slow = snapshot with { Target = target with { CommandTimeoutSeconds = 3 }, Revision = snapshot.Revision + 1 };
        Assert.Equal(ExternalDataErrors.Unavailable, (await ReadAsync("probe.slow",
            "SELECT MAX(CHECKSUM(a.name, b.name, c.name)) FROM sys.all_columns a CROSS JOIN sys.all_columns b CROSS JOIN sys.all_columns c", _ => 0, connection: slow)).Error);

        // Someone who holds the table does not leave the person waiting: it fails in seconds and works again when they let go.
        await using (var holder = new SqlConnection(ownerConnection))
        {
            await holder.OpenAsync(cancellationToken);
            holder.ChangeDatabase(DatabaseName);
            await using var held = (SqlTransaction)await holder.BeginTransactionAsync(cancellationToken);
            await using var write = new SqlCommand("UPDATE dbo.ProbeTable SET Value = 43 WHERE Id > 0;", holder, held);
            await write.ExecuteNonQueryAsync(cancellationToken);
            Assert.Equal(ExternalDataErrors.Unavailable, (await ReadAsync("probe.held", whole, _ => 0)).Error);
        }
        Assert.True((await ReadAsync("probe.free", whole, _ => 0)).IsSuccess);

        var impostor = snapshot with { ServerCertificate = TestServerCertificates.Other(), Revision = snapshot.Revision + 1 };
        Assert.Equal(ExternalDataErrors.NotReady, (await ReadAsync("probe.impostor", whole, _ => 0, connection: impostor)).Error);

        var logged = probe.Logs.GetSnapshot().Select(record => record.Message).ToArray();
        Assert.Contains(logged, message => message.StartsWith("External query probe.whole read 101 rows in ", StringComparison.Ordinal));
        Assert.Contains(logged, message => message.StartsWith("External query probe.renamed failed with the SQL Server error 207 ", StringComparison.Ordinal));
        Assert.Contains(logged, message => message.StartsWith("External query probe.held failed with the SQL Server error 1222 ", StringComparison.Ordinal));
        Assert.DoesNotContain(logged, message => message.Contains("SELECT", StringComparison.Ordinal) || message.Contains("ProbeTable", StringComparison.Ordinal)
            || message.Contains("Gone", StringComparison.Ordinal) || message.Contains("xxx", StringComparison.Ordinal));
        Assert.All(probe.Logs.GetSnapshot(), record => Assert.Null(record.Exception));
    }

    // The reads of one request share the connection: opening it costs more than most queries when the server is behind a tunnel.
    private static async Task VerifyModuleConnectionAsync(ExternalDatabaseProbe probe, ExternalDatabaseTarget target,
        ExternalDatabaseServerCertificate certificate, SqlConnection owner, CancellationToken cancellationToken)
    {
        var snapshot = probe.Snapshot(target, certificate, ProbePassword);
        var session = probe.CreateDataSession();
        async Task<Result<IReadOnlyList<int>>> ReadAsync(string sql, ExternalDatabaseTestRow connection, int maximumRows = 200) =>
            await session.ListAsync(connection, new("probe.shared", sql, maximumRows), record => record.GetInt32(0), cancellationToken);
        const string ids = "SELECT Id FROM dbo.ProbeTable";

        Assert.Empty(await ReaderSessionsAsync(owner, 0, cancellationToken));
        Assert.True((await ReadAsync(ids, snapshot)).IsSuccess);
        var first = Assert.Single(await ReaderSessionsAsync(owner, 1, cancellationToken));
        Assert.True((await ReadAsync("SELECT Value FROM dbo.ProbeTable", snapshot)).IsSuccess);
        Assert.Equal(first, Assert.Single(await ReaderSessionsAsync(owner, 1, cancellationToken)));
        // The limits of the session and a read that holds nothing open last from one query to the next.
        Assert.Equal([2500], (await ReadAsync("SELECT @@LOCK_TIMEOUT", snapshot)).Value);
        Assert.Equal([1], (await ReadAsync("SELECT @@TRANCOUNT", snapshot)).Value);
        // Each query is one round trip, which behind a tunnel is what costs, and leaves no transaction open.
        var before = await ReaderRoundTripsAsync(owner, first.Id, cancellationToken);
        Assert.True((await ReadAsync("WITH ids AS (SELECT Id FROM dbo.ProbeTable) SELECT Id FROM ids -- the end", snapshot)).IsSuccess);
        Assert.Equal((before.Trips + 1, 0), await ReaderRoundTripsAsync(owner, first.Id, cancellationToken));

        // What failed or was cut is not used again.
        Assert.True((await ReadAsync("SELECT Gone FROM dbo.ProbeTable", snapshot)).IsFailure);
        Assert.Empty(await ReaderSessionsAsync(owner, 0, cancellationToken));
        Assert.Equal(ExternalDataErrors.TooManyRows, (await ReadAsync(ids, snapshot, maximumRows: 5)).Error);
        Assert.Empty(await ReaderSessionsAsync(owner, 0, cancellationToken));

        // A connection saved again, with another certificate, is verified again even if the previous one is still open.
        Assert.True((await ReadAsync(ids, snapshot)).IsSuccess);
        var second = Assert.Single(await ReaderSessionsAsync(owner, 1, cancellationToken));
        Assert.NotEqual(first, second);
        var saved = snapshot with { Revision = snapshot.Revision + 1 };
        Assert.Equal(ExternalDataErrors.NotReady,
            (await ReadAsync(ids, saved with { ServerCertificate = TestServerCertificates.Other() })).Error);
        Assert.Empty(await ReaderSessionsAsync(owner, 0, cancellationToken));
        Assert.True((await ReadAsync(ids, saved)).IsSuccess);

        // The end of the request closes it.
        session.Dispose();
        Assert.Empty(await ReaderSessionsAsync(owner, 0, cancellationToken));
    }

    private static async Task<(int Trips, int Transactions)> ReaderRoundTripsAsync(SqlConnection owner, short session, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand("""
            SELECT c.num_reads, s.open_transaction_count FROM sys.dm_exec_connections c
            JOIN sys.dm_exec_sessions s ON s.session_id = c.session_id WHERE c.session_id = @session;
            """, owner);
        command.Parameters.AddWithValue("@session", session);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        Assert.True(await reader.ReadAsync(cancellationToken));
        return (reader.GetInt32(0), reader.GetInt32(1));
    }

    /// <summary>The open sessions of the reader. SQL Server takes an instant to notice a close, so it waits for the expected number.</summary>
    private static async Task<IReadOnlyList<(short Id, DateTime Since)>> ReaderSessionsAsync(SqlConnection owner, int expected,
        CancellationToken cancellationToken)
    {
        List<(short, DateTime)> sessions = [];
        for (var attempt = 0; attempt < 20; attempt++)
        {
            sessions.Clear();
            await using (var command = new SqlCommand(
                "SELECT session_id, login_time FROM sys.dm_exec_sessions WHERE login_name = N'stage3_reader';", owner))
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    sessions.Add((reader.GetInt16(0), reader.GetDateTime(1)));
                }
            }

            if (sessions.Count == expected)
            {
                break;
            }

            await Task.Delay(100, cancellationToken);
        }

        return sessions;
    }

    private const string SqlServerConfiguration = """
        [network]
        tlscert = /var/opt/mssql/fixed-certificate.pem
        tlskey = /var/opt/mssql/fixed-certificate.key
        tlsprotocols = 1.2
        forceencryption = 0

        """;

    private static async Task OpenAndCreateDatabasesAsync(SqlConnection owner, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (owner.State != ConnectionState.Open)
                {
                    await owner.OpenAsync(cancellationToken);
                }

                await ExecuteAsync(owner, """
                    IF DB_ID(N'external_databases_test') IS NULL CREATE DATABASE external_databases_test;
                    IF DB_ID(N'external_databases_other') IS NULL CREATE DATABASE external_databases_other;
                    """, cancellationToken);
                return;
            }
            catch (Exception exception) when (attempt < 5 && !cancellationToken.IsCancellationRequested
                && exception is SqlException or InvalidOperationException or IOException)
            {
                await owner.CloseAsync();
                SqlConnection.ClearPool(owner);
                await Task.Delay(500, cancellationToken);
            }
        }
    }

    private static async Task ExecuteAsync(SqlConnection connection, string sql, CancellationToken cancellationToken)
    {
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
