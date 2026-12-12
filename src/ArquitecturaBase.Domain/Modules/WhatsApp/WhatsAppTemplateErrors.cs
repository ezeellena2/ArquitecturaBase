using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.WhatsApp;

public static class WhatsAppTemplateErrors
{
    public static readonly Error Unavailable = Error.Conflict(
        "WhatsApp.Template.Unavailable", "There is no compatible approved WhatsApp template.");

    public static readonly Error Changed = Error.Conflict(
        "WhatsApp.Template.Changed", "The approved WhatsApp template changed. Review it before sending.");

    public static readonly Error LookupUnavailable = Error.ServiceUnavailable(
        "WhatsApp.Template.LookupUnavailable", "The approved WhatsApp template could not be checked.");
}
