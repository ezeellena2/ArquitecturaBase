using ArquitecturaBase.Application.Modules.ExternalDatabases.Models;
using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Api.Modules.ExternalDatabases.Contracts;

public sealed record SaveExternalDatabaseHttpRequest(string Code, string Name, string Host, int Port, string DatabaseName,
    string SqlUserName, string? Password, ExternalDatabaseTlsMode TlsMode, string? HostNameInCertificate,
    bool IsEnabled = true, int CommandTimeoutSeconds = 10, long? ExpectedRevision = null, string? ServerCertificate = null)
{
    internal SaveExternalDatabaseRequest ToRequest(Guid? id) =>
        new(id, ExpectedRevision, Code, Name, Host, Port, DatabaseName, SqlUserName, Password, TlsMode,
            HostNameInCertificate, CommandTimeoutSeconds, IsEnabled, ServerCertificate);

    public override string ToString() => "SaveExternalDatabaseHttpRequest { [REDACTED] }";
}
