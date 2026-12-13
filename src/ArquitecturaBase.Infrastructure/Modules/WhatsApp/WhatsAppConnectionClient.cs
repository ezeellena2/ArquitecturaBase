using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using ArquitecturaBase.Application.Interfaces.Integrations.Identity;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;
using OpenTelemetry;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class WhatsAppConnectionClient(
    HttpClient http, IOptions<WhatsAppOptions> options, TimeProvider clock, IPublicOrigin publicOrigin)
    : IWhatsAppConnectionClient
{
    private const string Unknown = "unknown";
    private const string WebhookPath = "webhooks/whatsapp";
    private const string Approved = "approved";
    private static readonly string[] Languages = ["es", "en"];

    public async Task<Result<WhatsAppConnectionStatusResponse>> ReadAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var secrets = new WhatsAppConnectionSecrets(HasValue(settings.AccessToken), HasValue(settings.AppSecret), HasValue(settings.VerifyToken));
        var templates = new[]
        {
            new WhatsAppConnectionTemplate("loginCode", TemplateName(settings.Templates?.LoginCode, "codigo_ingreso"), Unknown),
            new WhatsAppConnectionTemplate("invitation", TemplateName(settings.Templates?.Invitation, "invitacion_acceso"), Unknown),
        };
        var snapshot = new WhatsAppConnectionStatusResponse("not_configured", null, null, null, null, settings.GraphApiVersion,
            null, null, null, secrets, templates, clock.GetUtcNow(), null, null, new());
        if (!HasValue(settings.PhoneNumberId) || !secrets.HasAccessToken)
        {
            return snapshot;
        }

        snapshot = snapshot with { State = "degraded", PhoneNumberId = settings.PhoneNumberId, WabaId = settings.WabaId };
        const string phoneFields = "display_phone_number,verified_name,status,health_status,webhook_configuration";
        var phone = await ReadGraphAsync($"{Uri.EscapeDataString(settings.PhoneNumberId!)}?fields={phoneFields}",
            settings.AccessToken!, WhatsAppConnectionErrors.PhoneUnavailable, cancellationToken);
        if (phone.Unavailable)
        {
            return WhatsAppConnectionErrors.MetaUnavailable;
        }

        // If the business token failed, only a separately authenticated inspection can still identify it.
        var appId = AppIdOf(settings.MetaAppId);
        if (phone.IssueCode is not null)
        {
            var inspection = await ReadTokenAsync(settings, appId, cancellationToken);
            if (inspection.Unavailable)
            {
                return WhatsAppConnectionErrors.MetaUnavailable;
            }
            var primary = inspection.IssueCode == WhatsAppConnectionErrors.TokenExpired ? inspection.IssueCode : phone.IssueCode;
            return WithInspection(snapshot, inspection) with
            {
                IssueCode = primary,
                Issues = RowIssues(primary, phone.IssueCode, appId is not null ? inspection.IssueCode : null),
            };
        }

        var health = Value(phone.Body, "health_status");
        var reportedAccountId = AccountIdOf(health);
        var accountMatches = reportedAccountId is not null && reportedAccountId == settings.WabaId;
        var webhooks = Value(phone.Body, "webhook_configuration");
        var subscriptions = new GraphRead();
        string? templateIssue = null;
        if (accountMatches)
        {
            var account = Uri.EscapeDataString(settings.WabaId!);
            var subscriptionsTask = ReadGraphAsync($"{account}/subscribed_apps", settings.AccessToken!,
                WhatsAppConnectionErrors.AppUnverified, cancellationToken);
            var templateTasks = templates.Select(template => ReadTemplateAsync(account, template, settings.AccessToken!, cancellationToken)).ToArray();
            subscriptions = await subscriptionsTask;
            var reads = await Task.WhenAll(templateTasks);
            if (subscriptions.Unavailable || reads.Any(read => read.Unavailable))
            {
                return WhatsAppConnectionErrors.MetaUnavailable;
            }

            snapshot = snapshot with { Templates = reads.Select(read => read.Template).ToArray() };
            templateIssue = reads.Select(read => read.IssueCode).FirstOrDefault(issue => issue is not null);
        }

        var apps = Items(subscriptions.Body);
        var hasMoreApps = HasValue(Text(Value(subscriptions.Body, "paging"), "next"));
        if (appId is null && apps.Length == 1 && !hasMoreApps)
        {
            appId = AppIdOf(Text(Value(apps[0], "whatsapp_business_api_data"), "id"));
        }

        var token = await ReadTokenAsync(settings, appId, cancellationToken);
        if (token.Unavailable)
        {
            return WhatsAppConnectionErrors.MetaUnavailable;
        }

        var subscribedApp = apps.FirstOrDefault(app => appId is not null
            && Text(Value(app, "whatsapp_business_api_data"), "id") == appId);
        var webhook = !accountMatches ? null : CallbackUrl(Text(webhooks, "phone_number"))
            ?? CallbackUrl(Text(webhooks, "whatsapp_business_account"))
            ?? CallbackUrl(Text(subscribedApp, "override_callback_uri"))
            ?? CallbackUrl(Text(webhooks, "application"));
        var display = Text(phone.Body, "display_phone_number");
        var phoneIssue = HasValue(display) && Text(phone.Body, "status") == "CONNECTED"
            ? Text(health, "can_send_message") switch
            {
                "AVAILABLE" => null,
                "LIMITED" => HasPendingDisplayName(health)
                    ? WhatsAppConnectionErrors.PhoneDisplayNamePending : WhatsAppConnectionErrors.PhoneMessagingLimited,
                _ => WhatsAppConnectionErrors.PhoneUnavailable,
            }
            : WhatsAppConnectionErrors.PhoneUnavailable;
        var isSubscribed = subscribedApp.ValueKind != JsonValueKind.Undefined;
        // M6: a number without its own webhook falls back to the app's, which may belong to another installation.
        var webhookElsewhere = webhook is not null && !DeliversHere(webhook);
        var webhookConnected = isSubscribed && webhook is not null && !webhookElsewhere;
        // An incomplete subscription list cannot establish that this app is absent.
        var webhookIssue = webhookElsewhere
            || (!webhookConnected && accountMatches && Value(subscriptions.Body, "data").ValueKind == JsonValueKind.Array
                && (isSubscribed || !hasMoreApps && (appId is not null || apps.Length == 0)))
            ? WhatsAppConnectionErrors.WebhookMissing : null;
        var accountIssue = HasValue(settings.WabaId) && reportedAccountId is not null && !accountMatches
            ? WhatsAppConnectionErrors.AccountMismatch : null;
        var issue = accountIssue ?? token.IssueCode ?? subscriptions.IssueCode ?? templateIssue ?? phoneIssue
            ?? (!webhookConnected ? WhatsAppConnectionErrors.WebhookMissing : null);
        var connected = issue is null && secrets.HasAppSecret && secrets.HasWebhookVerifyToken
            && snapshot.Templates.All(template => template.Status == Approved);

        return WithInspection(snapshot, token) with
        {
            State = connected ? "connected" : "degraded",
            DisplayPhoneNumber = display,
            VerifiedBusinessName = Text(phone.Body, "verified_name"),
            WebhookCallbackUrl = webhook,
            IssueCode = issue,
            Issues = RowIssues(accountIssue, appId is not null || accountMatches ? token.IssueCode : null,
                subscriptions.IssueCode, templateIssue, phoneIssue, webhookIssue),
        };
    }

    private static WhatsAppConnectionIssues RowIssues(params string?[] codes)
    {
        var issues = new WhatsAppConnectionIssues();
        foreach (var code in codes)
        {
            issues = code switch
            {
                WhatsAppConnectionErrors.AccountMismatch when issues.BusinessAccount is null => issues with { BusinessAccount = code },
                WhatsAppConnectionErrors.TokenExpired or WhatsAppConnectionErrors.TokenRejected or WhatsAppConnectionErrors.PermissionDenied
                    when issues.AccessToken is null => issues with { AccessToken = code },
                WhatsAppConnectionErrors.AppUnverified when issues.MetaApp is null => issues with { MetaApp = code },
                WhatsAppConnectionErrors.PhoneUnavailable or WhatsAppConnectionErrors.PhoneMessagingLimited or WhatsAppConnectionErrors.PhoneDisplayNamePending
                    when issues.Number is null => issues with { Number = code },
                WhatsAppConnectionErrors.WebhookMissing when issues.Webhook is null => issues with { Webhook = code },
                _ => issues,
            };
        }
        return issues;
    }

    private async Task<TokenRead> ReadTokenAsync(WhatsAppOptions settings, string? appId, CancellationToken cancellationToken)
    {
        if (appId is null || !HasValue(settings.AppSecret))
        {
            return new(null, null, null, WhatsAppConnectionErrors.AppUnverified, false);
        }

        // Meta requires the inspected token as a query argument. Do not instrument this request or record its URI.
        using var suppression = SuppressInstrumentationScope.Begin();
        var read = await ReadGraphAsync($"debug_token?input_token={Uri.EscapeDataString(settings.AccessToken!)}",
            $"{appId}|{settings.AppSecret}", WhatsAppConnectionErrors.AppUnverified, cancellationToken);
        if (read.Unavailable || read.IssueCode is not null)
        {
            // Errors authenticating debug_token refer to the app credential. The inspected token's result is inside data.
            return new(null, null, null, WhatsAppConnectionErrors.AppUnverified, read.Unavailable);
        }

        var data = Value(read.Body, "data");
        var expiryValue = Value(data, "expires_at");
        var expiresAt = expiryValue.ValueKind == JsonValueKind.Number && expiryValue.TryGetInt64(out var seconds)
            && seconds is > 0 and <= 253402300799L ? DateTimeOffset.FromUnixTimeSeconds(seconds) : (DateTimeOffset?)null;
        var id = AppIdOf(Text(data, "app_id"));
        var name = Text(data, "application");
        var scopes = Value(data, "scopes");
        var expired = expiresAt <= clock.GetUtcNow() || Number(Value(data, "error"), "subcode") == 463;
        var issue = expired ? WhatsAppConnectionErrors.TokenExpired : Value(data, "is_valid").ValueKind switch
        {
            JsonValueKind.False => WhatsAppConnectionErrors.TokenRejected,
            JsonValueKind.True when scopes.ValueKind == JsonValueKind.Array && !HasRequiredScopes(scopes) =>
                WhatsAppConnectionErrors.PermissionDenied,
            JsonValueKind.True when id == appId && HasValue(name) && scopes.ValueKind == JsonValueKind.Array => null,
            _ => WhatsAppConnectionErrors.AppUnverified,
        };

        return id == appId ? new(id, name, expiresAt, issue, false) : new(null, null, expiresAt, issue, false);
    }

    private async Task<TemplateRead> ReadTemplateAsync(string account, WhatsAppConnectionTemplate template,
        string accessToken, CancellationToken cancellationToken)
    {
        var name = Uri.EscapeDataString(template.Name);
        var languages = Uri.EscapeDataString("""["es","en"]""");
        var read = await ReadGraphAsync($"{account}/message_templates?name={name}&language={languages}&fields=name,language,status",
            accessToken, WhatsAppConnectionErrors.PermissionDenied, cancellationToken);
        if (read.Unavailable || read.IssueCode is not null)
        {
            return new(template, read.IssueCode, read.Unavailable);
        }
        if (Value(read.Body, "data").ValueKind != JsonValueKind.Array)
        {
            return new(template, null, true);
        }

        var matches = Items(read.Body).Where(row => Text(row, "name") == template.Name).ToArray();
        string[] statuses = Languages.Select(language => TemplateStatus(matches, language)).ToArray();
        var status = statuses.Contains("rejected") ? "rejected" : statuses.Contains("missing") ? "missing"
            : statuses.Contains("pending") ? "pending" : statuses.All(value => value == Approved) ? Approved : Unknown;
        return new(template with { Status = status }, null, false);
    }

    private async Task<GraphRead> ReadGraphAsync(string path, string authorization, string fallback, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{options.Value.GraphApiVersion}/{path}");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authorization);
        try
        {
            using var response = await http.SendAsync(request, cancellationToken);
            if ((int)response.StatusCode >= 500 || response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
            {
                return new(default, null, true);
            }
            using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken),
                cancellationToken: cancellationToken);
            var root = document.RootElement;
            var error = Value(root, "error");
            if (root.ValueKind != JsonValueKind.Object || Value(error, "is_transient").ValueKind == JsonValueKind.True
                || Number(error, "code") is 4 or 17 or 613 or 80008)
            {
                return new(default, null, true);
            }
            if (response.IsSuccessStatusCode && error.ValueKind == JsonValueKind.Undefined)
            {
                return new(root.Clone(), null, false);
            }
            return new(default, ErrorCode(error, fallback), false);
        }
        catch (HttpRequestException)
        {
            return new(default, null, true);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new(default, null, true);
        }
        catch (JsonException)
        {
            return new(default, null, true);
        }
    }

    private WhatsAppConnectionStatusResponse WithInspection(WhatsAppConnectionStatusResponse snapshot, TokenRead token) =>
        snapshot with { MetaAppId = token.AppId, MetaAppName = token.Name, TokenExpiresAtUtc = token.ExpiresAtUtc, CheckedAtUtc = clock.GetUtcNow() };

    private static string TemplateStatus(JsonElement[] rows, string language) =>
        Text(rows.FirstOrDefault(row => Text(row, "language") == language), "status") switch
        {
            "APPROVED" => Approved,
            "PENDING" or "IN_APPEAL" => "pending",
            "REJECTED" => "rejected",
            null => "missing",
            _ => Unknown,
        };

    private static string ErrorCode(JsonElement error, string fallback) => Number(error, "code") switch
    {
        190 when Number(error, "error_subcode") == 463 => WhatsAppConnectionErrors.TokenExpired,
        190 or 102 => WhatsAppConnectionErrors.TokenRejected,
        10 or 200 => WhatsAppConnectionErrors.PermissionDenied,
        _ => fallback,
    };

    private static bool HasRequiredScopes(JsonElement scopes)
    {
        var names = scopes.EnumerateArray().Where(scope => scope.ValueKind == JsonValueKind.String)
            .Select(scope => scope.GetString()).ToHashSet(StringComparer.Ordinal);
        return names.Contains("whatsapp_business_management") && names.Contains("whatsapp_business_messaging");
    }

    private static string? AccountIdOf(JsonElement health)
    {
        var entities = Value(health, "entities");
        return entities.ValueKind == JsonValueKind.Array
            ? Text(entities.EnumerateArray().FirstOrDefault(entity => Text(entity, "entity_type") == "WABA"), "id")
            : null;
    }

    private static bool HasPendingDisplayName(JsonElement health)
    {
        const string pendingDisplayName = "Your display name has not been approved yet.";
        return Value(health, "entities") is { ValueKind: JsonValueKind.Array } entities
            && entities.EnumerateArray().Any(entity => Text(entity, "entity_type") == "PHONE_NUMBER"
                && Text(entity, "can_send_message") == "LIMITED"
                && Value(entity, "additional_info") is { ValueKind: JsonValueKind.Array } details
                && details.EnumerateArray().Any(detail => detail.ValueKind == JsonValueKind.String
                    && detail.GetString()!.StartsWith(pendingDisplayName, StringComparison.OrdinalIgnoreCase)));
    }

    private static JsonElement Value(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static string? Text(JsonElement item, string name) =>
        Value(item, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private static int? Number(JsonElement item, string name) =>
        Value(item, name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt32(out var number) ? number : null;

    private static JsonElement[] Items(JsonElement item) =>
        Value(item, "data") is { ValueKind: JsonValueKind.Array } data ? [.. data.EnumerateArray()] : [];

    // Meta delivers here when the effective URL is this installation's public origin plus the webhook route. Without
    // Authentication:Issuer there is nothing to compare against, so the URL stands.
    private bool DeliversHere(string webhook)
    {
        if (publicOrigin.Value is not { } origin)
        {
            return true;
        }

        var own = new Uri(origin, WebhookPath);
        var url = new Uri(webhook, UriKind.Absolute);
        return Uri.Compare(url, own, UriComponents.SchemeAndServer, UriFormat.Unescaped, StringComparison.OrdinalIgnoreCase) == 0
            && string.Equals(url.AbsolutePath.TrimEnd('/'), own.AbsolutePath.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    private static string? CallbackUrl(string? value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps && url.UserInfo.Length == 0
            ? url.GetLeftPart(UriPartial.Path) : null;

    private static string? AppIdOf(string? value) => HasValue(value) && value!.All(char.IsAsciiDigit) ? value : null;
    private static string TemplateName(string? value, string fallback) => HasValue(value) ? value! : fallback;
    private static bool HasValue(string? value) => !string.IsNullOrWhiteSpace(value);

    private readonly record struct GraphRead(JsonElement Body, string? IssueCode, bool Unavailable);
    private sealed record TokenRead(string? AppId, string? Name, DateTimeOffset? ExpiresAtUtc, string? IssueCode, bool Unavailable);
    private sealed record TemplateRead(WhatsAppConnectionTemplate Template, string? IssueCode, bool Unavailable);
}
