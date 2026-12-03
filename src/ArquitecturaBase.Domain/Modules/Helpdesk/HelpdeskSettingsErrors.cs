using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.Helpdesk;

public static class HelpdeskSettingsErrors
{
    public static readonly Error RevisionConflict = Error.Conflict("Helpdesk.Settings.RevisionConflict", "Another person changed the support settings. Reload them.");
    public static readonly Error Invalid = Error.Validation("Helpdesk.Settings.Invalid", "A support setting is out of its range.");
    public static readonly Error OutOfRange = Error.Validation("Helpdesk.Settings.OutOfRange", "A support setting is out of its range.");
}
