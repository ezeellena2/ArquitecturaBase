using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Domain.Modules.WhatsApp;

public static class WhatsAppConnectionErrors
{
    public const string TokenExpired = "WhatsApp.Connection.TokenExpired";
    public const string TokenRejected = "WhatsApp.Connection.TokenRejected";
    public const string PermissionDenied = "WhatsApp.Connection.PermissionDenied";
    public const string AppUnverified = "WhatsApp.Connection.AppUnverified";
    public const string AccountMismatch = "WhatsApp.Connection.AccountMismatch";
    public const string PhoneUnavailable = "WhatsApp.Connection.PhoneUnavailable";
    public const string PhoneMessagingLimited = "WhatsApp.Connection.PhoneMessagingLimited";
    public const string PhoneDisplayNamePending = "WhatsApp.Connection.PhoneDisplayNamePending";
    public const string WebhookMissing = "WhatsApp.Connection.WebhookMissing";

    public static readonly Error MetaUnavailable = Error.ServiceUnavailable(
        "WhatsApp.Connection.MetaUnavailable", "Meta did not respond to the WhatsApp connection check.");
}
