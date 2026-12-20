using System.Data;
using System.Net;
using System.Net.Sockets;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;
using ArquitecturaBase.Domain.Results;
using ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Security;
using Microsoft.Data.SqlClient;

namespace ArquitecturaBase.Infrastructure.Modules.ExternalDatabases.Sql;

internal sealed class SqlClientExternalDatabaseConnector(ExternalDatabaseTargetPolicy destinations, ExternalDatabasesKeyRing passwords)
    : IExternalDatabaseTester
{
    // Kinds of the rows below. 4 is any other permission, which only has to read.
    private const int ServerPermission = 1;
    private const int DatabasePermission = 2;
    private const int SecurablePermission = 3;
    private const int Unverifiable = 5;

    // SqlClient 6.1.8 reports a certificate that the pin rejects with these numbers, before sending the login: the managed
    // SNI of Linux and the native one of Windows (AB-353, checked against the fake TDS server).
    private const int ManagedCertificateRejected = -2146893019;
    private const int NativeCertificateRejected = -2146762480;

    // The database scope: its permissions, what is granted to the user and its roles on any securable and the fixed roles.
    // It runs in every database the login can open, tempdb included: code of dbo in tempdb writes in msdb, master and the
    // databases of sa with cross-database ownership chaining, which tempdb has on. Kind 2 is the tested database.
    private const string DatabaseScopeChecks = """
        SELECT CASE WHEN DB_NAME() = @target THEN 2 ELSE 4 END AS kind, permission_name COLLATE DATABASE_DEFAULT AS permission_name
        FROM sys.fn_my_permissions(NULL, 'DATABASE')
        UNION ALL
        -- Grants to the user and its roles on any securable, system objects included (the SQL Agent roles of msdb).
        SELECT 4, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.database_permissions AS permissions
        WHERE permissions.state IN ('G', 'W') AND permissions.grantee_principal_id <> DATABASE_PRINCIPAL_ID(N'public')
            AND permissions.grantee_principal_id IN (SELECT principal_id FROM sys.user_token WHERE usage = 'GRANT OR DENY')
        UNION ALL
        SELECT 4, N'CONTROL'
        WHERE IS_MEMBER(N'db_owner') = 1 OR IS_MEMBER(N'db_datawriter') = 1 OR IS_MEMBER(N'db_ddladmin') = 1
            OR IS_MEMBER(N'db_securityadmin') = 1 OR IS_MEMBER(N'db_backupoperator') = 1 OR IS_MEMBER(N'db_accessadmin') = 1
        """;

    // tempdb: its database scope and what is granted to public on its securables, temporary objects aside. Its catalog is
    // not read, and a trigger or a module of dbo there chains to msdb and to the databases of sa with cross-database
    // ownership chaining, so a grant to public counts too. By default public has none there.
    private const string TempdbChecks = DatabaseScopeChecks + """

        UNION ALL
        SELECT 4, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.database_permissions AS permissions
        WHERE permissions.state IN ('G', 'W') AND permissions.grantee_principal_id = DATABASE_PRINCIPAL_ID(N'public')
            AND permissions.class <> 0 AND NOT (permissions.class = 1 AND permissions.major_id < 0)
        """;

    // The database scope and the catalog: objects, schemas, users, roles and services. It runs in every database the login
    // can open but tempdb, whose catalog lists the temporary objects of every session: reading it waits for any of them that
    // was created inside a transaction (AB-371). Kind 3 is the tested database.
    private const string DatabaseChecks = DatabaseScopeChecks + """

        UNION ALL
        SELECT CASE WHEN DB_NAME() = @target THEN 3 ELSE 4 END, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.objects AS objects
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(SCHEMA_NAME(objects.schema_id)) + N'.' + QUOTENAME(objects.name), 'OBJECT') AS permissions
        WHERE objects.is_ms_shipped = 0
        UNION ALL
        SELECT CASE WHEN DB_NAME() = @target THEN 3 ELSE 4 END, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.schemas AS schemas
        JOIN sys.database_principals AS owners ON owners.principal_id = schemas.principal_id
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(schemas.name), 'SCHEMA') AS permissions
        WHERE schemas.name NOT IN (N'sys', N'INFORMATION_SCHEMA')
            -- Each role and guest own an empty schema with their name. Objects in it are checked above.
            AND NOT (schemas.name = owners.name AND (owners.type = 'R' OR owners.principal_id = DATABASE_PRINCIPAL_ID(N'guest')))
        UNION ALL
        SELECT 4, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.database_principals AS principals
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(principals.name),
            CASE principals.type WHEN 'R' THEN 'ROLE' WHEN 'A' THEN 'APPLICATION ROLE' ELSE 'USER' END) AS permissions
        WHERE principals.type IN ('S', 'U', 'G', 'E', 'X', 'C', 'K', 'R', 'A') AND principals.principal_id <> DATABASE_PRINCIPAL_ID()
        UNION ALL
        SELECT 4, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.services AS services
        CROSS APPLY sys.fn_my_permissions(N'[' + REPLACE(services.name, N']', N']]') + N']', 'SERVICE') AS permissions;
        """;

    // Reads permission metadata only: the server, other logins and server roles, linked servers and every database (of
    // tempdb, its database scope and the grants to public), one result set each. Effective permissions count, and so does
    // any grant to the login, the user or their roles.
    private const string ServerChecks = """
        SET NOCOUNT ON;
        DECLARE @target sysname = DB_NAME();
        SELECT 1 AS kind, permission_name COLLATE DATABASE_DEFAULT AS permission_name FROM sys.fn_my_permissions(NULL, 'SERVER')
        UNION ALL
        SELECT 4, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.server_principals AS principals
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(principals.name),
            CASE principals.type WHEN 'R' THEN 'SERVER ROLE' ELSE 'LOGIN' END) AS permissions
        WHERE principals.type IN ('S', 'U', 'G', 'E', 'X', 'C', 'K', 'R') AND principals.sid <> SUSER_SID()
        UNION ALL
        SELECT 4, permissions.permission_name COLLATE DATABASE_DEFAULT
        FROM sys.server_permissions AS permissions
        WHERE permissions.state IN ('G', 'W')
            AND permissions.grantee_principal_id NOT IN (SELECT principal_id FROM sys.server_principals WHERE name = N'public')
            AND permissions.grantee_principal_id IN (SELECT principal_id FROM sys.login_token WHERE usage = 'GRANT OR DENY')
        UNION ALL
        SELECT 4, N'CONTROL'
        WHERE IS_SRVROLEMEMBER(N'sysadmin') = 1 OR IS_SRVROLEMEMBER(N'serveradmin') = 1
            OR IS_SRVROLEMEMBER(N'securityadmin') = 1 OR IS_SRVROLEMEMBER(N'processadmin') = 1
            OR IS_SRVROLEMEMBER(N'setupadmin') = 1 OR IS_SRVROLEMEMBER(N'bulkadmin') = 1
            OR IS_SRVROLEMEMBER(N'diskadmin') = 1 OR IS_SRVROLEMEMBER(N'dbcreator') = 1
        UNION ALL
        -- Without VIEW ANY DATABASE the login sees only master, tempdb, this database and the ones it owns: the others
        -- would go unchecked.
        SELECT 5, N'HIDDEN DATABASES' WHERE HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DATABASE') = 0
        UNION ALL
        -- A linked server takes the login to a server this check cannot see. Without VIEW ANY DEFINITION its login
        -- mappings are hidden, so any linked server counts.
        SELECT 5, N'LINKED SERVER'
        FROM sys.servers AS servers
        WHERE servers.server_id <> 0 AND (servers.is_data_access_enabled = 1 OR servers.is_rpc_out_enabled = 1)
            AND (HAS_PERMS_BY_NAME(NULL, NULL, 'VIEW ANY DEFINITION') = 0 OR EXISTS (
                SELECT 1 FROM sys.linked_logins AS logins
                WHERE logins.server_id = servers.server_id AND (logins.local_principal_id = 0 OR logins.local_principal_id IN (
                    SELECT principal_id FROM sys.server_principals WHERE sid = SUSER_SID()))));
        -- tempdb is recreated at every start and every login creates objects there without permissions. Its catalog lists
        -- the temporary tables of every session and waits for those created inside a transaction, so it is not read
        -- (AB-371). What can reach another database through ownership chaining is still checked.
        BEGIN TRY
            EXEC tempdb.sys.sp_executesql @tempdbChecks, N'@target sysname', @target = @target;
        END TRY
        BEGIN CATCH
            SELECT 5 AS kind, N'DATABASE' AS permission_name;
        END CATCH;
        DECLARE @database sysname = (SELECT MIN(name) FROM sys.databases
            WHERE state = 0 AND HAS_DBACCESS(name) = 1 AND database_id <> 2);
        DECLARE @procedure nvarchar(300);
        WHILE @database IS NOT NULL
        BEGIN
            -- sp_executesql called through a database runs the batch in that database.
            SET @procedure = QUOTENAME(@database) + N'.sys.sp_executesql';
            BEGIN TRY
                EXEC @procedure @databaseChecks, N'@target sysname', @target = @target;
            END TRY
            BEGIN CATCH
                SELECT 5 AS kind, N'DATABASE' AS permission_name;
            END CATCH;
            SET @database = (SELECT MIN(name) FROM sys.databases
                WHERE state = 0 AND HAS_DBACCESS(name) = 1 AND database_id <> 2 AND name > @database);
        END;
        """;

    internal async Task<Result<SqlConnection>> OpenAsync(ExternalDatabaseTestRow snapshot, CancellationToken cancellationToken)
    {
        var destination = await destinations.ResolveAsync(snapshot.Target, cancellationToken);
        if (destination.IsFailure)
        {
            return destination.Error;
        }

        using var secret = passwords.Open(snapshot.Id, snapshot.Password);
        if (secret is null)
        {
            return ExternalDatabaseErrors.AuthenticationFailed;
        }

        using var pinned = snapshot.ServerCertificate is { } certificate ? PinnedServerCertificateFile.Write(certificate) : null;
        var settings = BuildConnectionOptions(snapshot.Target, destination.Value, pinned?.Path);
        var connection = new SqlConnection(settings.ConnectionString, new SqlCredential(snapshot.Target.SqlUserName, secret));
        var opened = false;
        try
        {
            await connection.OpenAsync(cancellationToken);
            opened = true;
            return connection;
        }
        catch (SqlException exception) when (pinned is not null &&
            exception.Number is ManagedCertificateRejected or NativeCertificateRejected)
        {
            return ExternalDatabaseErrors.ServerCertificateMismatch;
        }
        catch (SqlException exception) when (exception.Number is 18452 or 18456 or 18487 or 18488)
        {
            return ExternalDatabaseErrors.AuthenticationFailed;
        }
        catch (SqlException)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
        finally
        {
            // Each open uses its own temporary credential. Discard its pool when the caller closes the session.
            SqlConnection.ClearPool(connection);
            if (!opened)
            {
                await connection.DisposeAsync();
            }
        }
    }

    public async Task<Result> TestAsync(ExternalDatabaseTestRow snapshot, CancellationToken cancellationToken)
    {
        var result = await OpenAsync(snapshot, cancellationToken);
        if (result.IsFailure)
        {
            return result.Error;
        }

        await using var connection = result.Value;
        try
        {
            await using var command = new SqlCommand(ServerChecks, connection) { CommandTimeout = snapshot.Target.CommandTimeoutSeconds };
            command.Parameters.Add(new SqlParameter("@databaseChecks", SqlDbType.NVarChar, -1) { Value = DatabaseChecks });
            command.Parameters.Add(new SqlParameter("@tempdbChecks", SqlDbType.NVarChar, -1) { Value = TempdbChecks });
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(snapshot.Target.CommandTimeoutSeconds));
            await using var reader = await command.ExecuteReaderAsync(deadline.Token);
            var verifiedServer = false;
            var verifiedDatabase = false;
            var canRead = false;
            var unverifiable = false;
            do
            {
                while (await reader.ReadAsync(deadline.Token))
                {
                    var kind = reader.GetInt32(0);
                    var permission = reader.GetString(1);
                    if (kind == Unverifiable)
                    {
                        unverifiable = true;
                        continue;
                    }

                    if (!IsReadPermission(permission))
                    {
                        return ExternalDatabaseErrors.WritePrivilegeDetected;
                    }

                    verifiedServer |= kind == ServerPermission;
                    verifiedDatabase |= kind == DatabasePermission;
                    canRead |= kind is DatabasePermission or SecurablePermission && permission == "SELECT";
                }
            }
            while (await reader.NextResultAsync(deadline.Token));

            return !unverifiable && verifiedServer && verifiedDatabase && canRead
                ? Result.Success()
                : ExternalDatabaseErrors.ReadOnlyNotVerified;
        }
        catch (SqlException exception) when (exception.Number is 229 or 297 or 300)
        {
            return ExternalDatabaseErrors.ReadOnlyNotVerified;
        }
        catch (SqlException)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return ExternalDatabaseErrors.Unavailable;
        }
    }

    internal static SqlConnectionStringBuilder BuildConnectionOptions(ExternalDatabaseTarget target, IPAddress address,
        string? serverCertificatePath)
    {
        var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        var pinned = target.TlsMode == ExternalDatabaseTlsMode.PinnedServerCertificate;
        // Without ApplicationIntent=ReadOnly no availability group routes the login. A server SqlClient trusts can still
        // route it, or send it to a failover partner, so the network of the Api has to contain it (ADR 0041).
        var options = new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:{host},{target.Port}",
            InitialCatalog = target.DatabaseName,
            ConnectTimeout = 5,
            // A test opens one session: without session recovery SqlClient never logs in again by itself.
            ConnectRetryCount = 0,
            Pooling = true,
            PersistSecurityInfo = false,
            Encrypt = target.TlsMode == ExternalDatabaseTlsMode.Strict ? SqlConnectionEncryptOption.Strict : SqlConnectionEncryptOption.Mandatory,
            // TrustServerCertificate would skip the pinned certificate too: SqlClient checks it only while validating.
            TrustServerCertificate = false,
            // The pinned certificate replaces the chain and name checks of 127.0.0.1, which no authority certifies (AB-353).
            HostNameInCertificate = pinned ? "" : target.HostNameInCertificate ?? target.Host,
        };
        if (pinned)
        {
            options.ServerCertificate = serverCertificatePath
                ?? throw new InvalidOperationException("A pinned connection needs its server certificate.");
        }

        return options;
    }

    // Only these permissions read. Any other one writes, runs code or hands out permissions, also the ones that newer
    // SQL Server versions add.
    internal static bool IsReadPermission(string permission) =>
        permission is "CONNECT" or "CONNECT SQL" or "CONNECT ANY DATABASE" or "SELECT" or "SELECT ALL USER SECURABLES"
            or "REFERENCES" or "SHOWPLAN" or "UNMASK"
        || permission.StartsWith("VIEW ", StringComparison.Ordinal);
}
