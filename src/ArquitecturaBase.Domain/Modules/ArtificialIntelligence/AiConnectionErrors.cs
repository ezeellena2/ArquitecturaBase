using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

public static class AiConnectionErrors
{
    public static readonly Error Invalid = Error.Validation("Ai.Connection.Invalid", "The connection is invalid.");
    public static readonly Error CredentialRequired = Error.Validation("Ai.Connection.CredentialRequired", "A credential is required.");
    public static readonly Error HomeDailyQuotaInvalid = Error.Validation("Ai.Connection.HomeDailyQuotaInvalid",
        "The daily Home quota must be between one and the installation quota.");
    public static readonly Error RetentionInvalid = Error.Validation("Ai.Connection.RetentionInvalid",
        "The days to keep Home conversations go from one to the installation's ceiling.");
    public static readonly Error RegionInvalid = Error.Validation("Ai.Connection.RegionInvalid",
        "Choose a region from the list.");
    public static readonly Error EndpointInvalid = Error.Validation("Ai.Connection.EndpointInvalid",
        "Enter a public HTTPS URL, without user, password or parameters.");
    public static readonly Error EndpointNotAllowed = Error.Validation("Ai.Connection.EndpointNotAllowed",
        "This provider has a fixed destination and does not take a region or URL.");
    // ADR 0046: a key belongs to its provider and destination; a new destination needs a key entered again.
    public static readonly Error EndpointChanged = Error.Validation("Ai.Connection.EndpointChanged", "Changing the destination requires replacing or removing the credential.");
    public static readonly Error ProviderChanged = Error.Validation("Ai.Connection.ProviderChanged", "Changing provider requires replacing or removing the credential.");
    public static readonly Error RevisionConflict = Error.Conflict("Ai.Connection.RevisionConflict", "The connection changed. Review its current revision.");
    public static readonly Error RequestConflict = Error.Conflict("Ai.Connection.RequestConflict", "The request identifier was used with a different payload.");
    public static readonly Error ChangeNotFound = Error.NotFound("Ai.Connection.ChangeNotFound", "The change receipt was not found.");
    public static readonly Error SessionRequired = Error.Unauthorized("Ai.Connection.SessionRequired", "An authenticated operator is required.");
    // I7: a saved key that cannot be decrypted is not a bug of the server: whoever administers fixes it by replacing the key.
    public static readonly Error CredentialUnavailable = Error.Conflict("Ai.Connection.CredentialUnavailable", "The stored credential cannot be decrypted.");
}
