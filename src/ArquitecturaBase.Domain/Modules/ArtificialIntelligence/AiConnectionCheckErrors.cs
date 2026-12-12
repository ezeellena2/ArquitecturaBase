using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

public static class AiConnectionCheckErrors
{
    public static readonly Error Invalid = Error.Validation("Ai.ConnectionCheck.Invalid", "The check result is inconsistent.");
    public static readonly Error AlreadyFinished = Error.Conflict("Ai.ConnectionCheck.AlreadyFinished", "The check already finished.");
    public static readonly Error InProgress = Error.Conflict("Ai.ConnectionCheck.InProgress", "Another check of the connection is still running.");
    public static readonly Error NotFound = Error.NotFound("Ai.ConnectionCheck.NotFound", "The check was not found.");
    public static readonly Error ModelRequired = Error.Validation("Ai.ConnectionCheck.ModelRequired", "Save a model and a key before checking the connection.");
}
