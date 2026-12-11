namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public sealed record ExternalDatabaseTarget(string Host, int Port, string DatabaseName, string SqlUserName,
    ExternalDatabaseTlsMode TlsMode, string? HostNameInCertificate, int CommandTimeoutSeconds)
{
    internal bool HasSameIdentity(ExternalDatabaseTarget other) =>
        Host == other.Host && Port == other.Port && DatabaseName == other.DatabaseName &&
        SqlUserName == other.SqlUserName && TlsMode == other.TlsMode && HostNameInCertificate == other.HostNameInCertificate;
}
