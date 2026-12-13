using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

public sealed record ExternalDatabaseConnectionResponse(Guid Id, string Code, string Name, string Host, int Port,
    string DatabaseName, string SqlUserName, ExternalDatabaseTlsMode TlsMode, string? HostNameInCertificate,
    ExternalDatabaseServerCertificateResponse? ServerCertificate, int CommandTimeoutSeconds, bool IsEnabled,
    DateTime? LastTestedAtUtc, ExternalDatabaseTestStatus LastTestStatus, int? LastTestLatencyMs, string? LastTestErrorCode,
    long Revision)
{
    internal static ExternalDatabaseConnectionResponse From(ExternalDatabaseConnection connection) =>
        new(connection.Id, connection.Code, connection.Name, connection.Target.Host, connection.Target.Port,
            connection.Target.DatabaseName, connection.Target.SqlUserName, connection.Target.TlsMode,
            connection.Target.HostNameInCertificate,
            connection.ServerCertificate is null ? null : ExternalDatabaseServerCertificateResponse.From(connection.ServerCertificate),
            connection.Target.CommandTimeoutSeconds, connection.IsEnabled,
            connection.LastTestedAtUtc, connection.LastTestStatus, connection.LastTestLatencyMs, connection.LastTestErrorCode,
            connection.Revision);
}
