using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.BusinessForms;

public static class FormIconErrors
{
    public static readonly Error Invalid = Error.Validation("Forms.Icon.Invalid", "The icon has to be a single emoji.");
    public static readonly Error Changed = Error.Conflict("Forms.Icon.Changed", "The icon changed while it was being edited. Reload it and try again.");
}
