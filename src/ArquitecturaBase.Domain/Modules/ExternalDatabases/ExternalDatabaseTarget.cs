namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public sealed record ExternalDatabaseTarget(string Host, int Port, string DatabaseName, string SqlUserName,
    ExternalDatabaseTlsMode TlsMode, string? HostNameInCertificate, int CommandTimeoutSeconds);
