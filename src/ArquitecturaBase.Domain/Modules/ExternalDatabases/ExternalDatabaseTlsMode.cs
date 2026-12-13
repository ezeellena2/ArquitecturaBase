namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public enum ExternalDatabaseTlsMode
{
    Mandatory,
    Strict,
    /// <summary>
    /// Only for 127.0.0.1: SqlClient accepts only the certificate uploaded for the SQL Server behind the tunnel and never
    /// sends the login to another one (AB-353).
    /// </summary>
    PinnedServerCertificate
}
