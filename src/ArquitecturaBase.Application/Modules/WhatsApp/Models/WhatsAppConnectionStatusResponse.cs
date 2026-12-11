using System.Text.Json.Serialization;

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
    DateTimeOffset? TokenExpiresAtUtc,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] WhatsAppConnectionIssues? Issues = null);

public sealed record WhatsAppConnectionIssues(
    string? BusinessAccount = null,
    string? AccessToken = null,
    string? MetaApp = null,
    string? Number = null,
    string? Webhook = null);

public sealed record WhatsAppConnectionSecrets(bool HasAccessToken, bool HasAppSecret, bool HasWebhookVerifyToken);

public sealed record WhatsAppConnectionTemplate(string Kind, string Name, string Status);
