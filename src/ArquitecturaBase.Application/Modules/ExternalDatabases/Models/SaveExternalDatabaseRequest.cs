using ArquitecturaBase.Domain.Modules.ExternalDatabases;

namespace ArquitecturaBase.Application.Modules.ExternalDatabases.Models;

public sealed record SaveExternalDatabaseRequest(Guid? Id, long? ExpectedRevision, string Code, string Name, string Host,
    int Port, string DatabaseName, string SqlUserName, string? Password, ExternalDatabaseTlsMode TlsMode,
    string? HostNameInCertificate, int CommandTimeoutSeconds, bool IsEnabled, string? ServerCertificate = null)
{
    internal ExternalDatabaseTarget GetTarget() => new(Host.Trim().ToLowerInvariant(), Port, DatabaseName.Trim(),
        SqlUserName.Trim(), TlsMode, string.IsNullOrWhiteSpace(HostNameInCertificate) ? null : HostNameInCertificate.Trim(),
        CommandTimeoutSeconds);

    public override string ToString() => "SaveExternalDatabaseRequest { [REDACTED] }";
}
