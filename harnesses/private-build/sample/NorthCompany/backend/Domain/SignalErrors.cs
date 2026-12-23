using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Lighthouse;

public static class SignalErrors
{
    public static readonly Error NotFound = Error.NotFound("Lighthouse.Signal.NotFound", "The signal was not found.");
}
