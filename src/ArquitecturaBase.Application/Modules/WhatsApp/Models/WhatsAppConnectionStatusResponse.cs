namespace ArquitecturaBase.Application.Modules.WhatsApp.Models;

public sealed record WhatsAppConnectionStatusResponse(
    string State,
    string? DisplayPhoneNumber,
    string? VerifiedBusinessName,
    string? PhoneNumberId,
    string? WabaId,
    string GraphApiVersion,
    string? MetaAppId,
    string? MetaAppName,
    string? WebhookCallbackUrl,
    WhatsAppConnectionSecrets Secrets,
    IReadOnlyList<WhatsAppConnectionTemplate> Templates,
    DateTimeOffset CheckedAtUtc,
    string? IssueCode,
    DateTimeOffset? TokenExpiresAtUtc);

public sealed record WhatsAppConnectionSecrets(bool HasAccessToken, bool HasAppSecret, bool HasWebhookVerifyToken);

public sealed record WhatsAppConnectionTemplate(string Kind, string Name, string Status);
