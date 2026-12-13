using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ExternalDatabases;

public static class ExternalDatabaseErrors
{
    public static readonly Error NotFound = Error.NotFound("ExternalDatabases.Connection.NotFound", "The connection was not found.");
    public static readonly Error CodeInUse = Error.Conflict("ExternalDatabases.Connection.CodeInUse", "The connection code is already in use.");
    public static readonly Error RevisionConflict = Error.Conflict("ExternalDatabases.Connection.RevisionConflict", "The connection changed since it was read.");
    public static readonly Error DestinationNotAllowed = Error.Validation("ExternalDatabases.Connection.DestinationNotAllowed", "The connection destination is not allowed.");
    public static readonly Error PasswordRequiredForDestination = Error.Validation("ExternalDatabases.Connection.PasswordRequiredForDestination", "Enter a password for the new SQL destination.");
    public static readonly Error Unavailable = Error.ServiceUnavailable("ExternalDatabases.Connection.Unavailable", "The SQL Server is unavailable.");
    public static readonly Error AuthenticationFailed = Error.Validation("ExternalDatabases.Connection.AuthenticationFailed", "The SQL Server rejected the credentials.");
    public static readonly Error WritePrivilegeDetected = Error.Validation("ExternalDatabases.Connection.WritePrivilegeDetected", "The SQL account can write or change permissions.");
    public static readonly Error ReadOnlyNotVerified = Error.Validation("ExternalDatabases.Connection.ReadOnlyNotVerified", "The permissions of the SQL account could not be verified.");
    public static readonly Error ServerCertificateMismatch = Error.Validation("ExternalDatabases.Connection.ServerCertificateMismatch", "The SQL Server presented another certificate.");
    public static readonly Error ServerCertificateRequired = Error.Validation("ExternalDatabases.Connection.ServerCertificateRequired", "Upload the certificate of the SQL Server.");
    public static readonly Error ServerCertificateUnreadable = Error.Validation("ExternalDatabases.Connection.ServerCertificateUnreadable", "The file is not a certificate without its private key.");

    public static ValidationError DestinationField(string field, string message) =>
        new(DestinationNotAllowed.Code, DestinationNotAllowed.Description, new Dictionary<string, string[]> { [field] = [message] });
}
