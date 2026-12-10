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
    // The batch only reads permission metadata. Object permissions matter even when database-level permissions look safe.
    private const string Permissions = """
        SELECT 1 AS scope, permission_name FROM sys.fn_my_permissions(NULL, 'SERVER')
        UNION ALL
        SELECT 2, permission_name FROM sys.fn_my_permissions(NULL, 'DATABASE')
        UNION ALL
        SELECT 3, permissions.permission_name
        FROM sys.objects AS objects
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(SCHEMA_NAME(objects.schema_id)) + N'.' + QUOTENAME(objects.name), 'OBJECT') AS permissions
        WHERE objects.is_ms_shipped = 0
        UNION ALL
        SELECT 3, permissions.permission_name
        FROM sys.schemas AS schemas
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(schemas.name), 'SCHEMA') AS permissions
        WHERE schemas.name NOT IN (N'sys', N'INFORMATION_SCHEMA')
            -- The fixed reader role owns its legacy schema. Any user objects in it are checked above.
            AND (schemas.name <> N'db_datareader' OR schemas.principal_id <> DATABASE_PRINCIPAL_ID(N'db_datareader'))
        UNION ALL
        SELECT 3, permissions.permission_name
        FROM sys.server_principals AS principals
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(principals.name), 'LOGIN') AS permissions
        WHERE principals.type IN ('S', 'U', 'G', 'E', 'X') AND principals.name <> ORIGINAL_LOGIN()
        UNION ALL
        SELECT 3, permissions.permission_name
        FROM sys.database_principals AS principals
        CROSS APPLY sys.fn_my_permissions(QUOTENAME(principals.name), 'USER') AS permissions
        WHERE principals.type IN ('S', 'U', 'G', 'E', 'X') AND principals.name <> USER_NAME()
        UNION ALL
        SELECT 3, N'CONTROL'
        WHERE IS_SRVROLEMEMBER(N'sysadmin') = 1 OR IS_SRVROLEMEMBER(N'serveradmin') = 1
            OR IS_SRVROLEMEMBER(N'securityadmin') = 1 OR IS_SRVROLEMEMBER(N'processadmin') = 1
            OR IS_SRVROLEMEMBER(N'setupadmin') = 1 OR IS_SRVROLEMEMBER(N'bulkadmin') = 1
            OR IS_SRVROLEMEMBER(N'diskadmin') = 1 OR IS_SRVROLEMEMBER(N'dbcreator') = 1
            OR IS_MEMBER(N'db_owner') = 1 OR IS_MEMBER(N'db_datawriter') = 1
            OR IS_MEMBER(N'db_ddladmin') = 1 OR IS_MEMBER(N'db_securityadmin') = 1 OR IS_MEMBER(N'db_backupoperator') = 1
            OR IS_MEMBER(N'db_accessadmin') = 1;
        """;

    public async Task<Result> TestAsync(ExternalDatabaseTestRow snapshot, CancellationToken cancellationToken)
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

        var settings = BuildConnectionOptions(snapshot.Target, destination.Value);
        await using var connection = new SqlConnection(settings.ConnectionString, new SqlCredential(snapshot.Target.SqlUserName, secret));
        var opened = false;
        try
        {
            await connection.OpenAsync(cancellationToken);
            opened = true;
            await using var command = new SqlCommand(Permissions, connection) { CommandTimeout = snapshot.Target.CommandTimeoutSeconds };
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(snapshot.Target.CommandTimeoutSeconds));
            await using var reader = await command.ExecuteReaderAsync(deadline.Token);
            var verifiedServer = false;
            var verifiedDatabase = false;
            var canRead = false;
            while (await reader.ReadAsync(deadline.Token))
            {
                var scope = reader.GetInt32(0);
                var permission = reader.GetString(1);
                verifiedServer |= scope == 1;
                verifiedDatabase |= scope == 2;
                canRead |= scope is 2 or 3 && permission == "SELECT";
                if (IsWritePrivilege(permission))
                {
                    return ExternalDatabaseErrors.WritePrivilegeDetected;
                }
            }

            return verifiedServer && verifiedDatabase && canRead ? Result.Success() : ExternalDatabaseErrors.ReadOnlyNotVerified;
        }
        catch (SqlException exception) when (exception.Number is 18452 or 18456 or 18487 or 18488)
        {
            return ExternalDatabaseErrors.AuthenticationFailed;
        }
        catch (SqlException exception) when (opened && exception.Number is 229 or 297 or 300)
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
        finally
        {
            // SqlCredential is unique to this test. Remove its pool before disposing the temporary credential.
            SqlConnection.ClearPool(connection);
        }
    }

    internal static SqlConnectionStringBuilder BuildConnectionOptions(ExternalDatabaseTarget target, IPAddress address)
    {
        var host = address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        var trustTunnel = target.TlsMode == ExternalDatabaseTlsMode.TrustTunnelServerCertificate;
        return new SqlConnectionStringBuilder
        {
            DataSource = $"tcp:{host},{target.Port}",
            InitialCatalog = target.DatabaseName,
            ApplicationIntent = ApplicationIntent.ReadOnly,
            ConnectTimeout = 5,
            ConnectRetryCount = 1,
            Pooling = true,
            PersistSecurityInfo = false,
            Encrypt = target.TlsMode == ExternalDatabaseTlsMode.Strict ? SqlConnectionEncryptOption.Strict : SqlConnectionEncryptOption.Mandatory,
            TrustServerCertificate = trustTunnel,
            HostNameInCertificate = trustTunnel ? "" : target.HostNameInCertificate ?? target.Host,
        };
    }

    internal static bool IsWritePrivilege(string permission) =>
        permission is "INSERT" or "UPDATE" or "DELETE" or "ALTER" or "EXECUTE" or "CONTROL" or "TAKE OWNERSHIP"
            or "IMPERSONATE" or "ADMINISTER BULK OPERATIONS" or "ADMINISTER DATABASE BULK OPERATIONS" or "SHUTDOWN"
            or "UNSAFE ASSEMBLY" or "EXTERNAL ACCESS ASSEMBLY" or "KILL DATABASE CONNECTION"
            or "BACKUP DATABASE" or "BACKUP LOG"
        || permission.StartsWith("CREATE ", StringComparison.Ordinal)
        || permission.StartsWith("ALTER ", StringComparison.Ordinal)
        || permission.StartsWith("CONTROL ", StringComparison.Ordinal)
        || permission.StartsWith("IMPERSONATE ", StringComparison.Ordinal)
        || permission.StartsWith("EXECUTE ", StringComparison.Ordinal);
}
