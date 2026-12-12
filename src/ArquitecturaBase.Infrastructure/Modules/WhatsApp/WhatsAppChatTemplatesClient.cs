using System.Net.Http.Headers;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

internal sealed class WhatsAppChatTemplatesClient(HttpClient http, IOptions<WhatsAppOptions> options, IWhatsAppFlowProvider accountProvider)
    : IWhatsAppChatTemplates
{
    private const int PageLimit = 3;

    public Task<Result<WhatsAppApprovedChatTemplate>> FindResumeAsync(CancellationToken cancellationToken) =>
        FindAsync(options.Value.Templates.Resume, options.Value.Templates.ResumeLanguage, null, cancellationToken);

    public Task<Result<WhatsAppApprovedChatTemplate>> FindFlowAsync(string flowId, string culture, string startScreen,
        CancellationToken cancellationToken) =>
        !IsNumericId(flowId) || culture is not ("es" or "en") || string.IsNullOrWhiteSpace(startScreen)
            ? Task.FromResult<Result<WhatsAppApprovedChatTemplate>>(WhatsAppTemplateErrors.Unavailable)
            : FindAsync("form_" + flowId, culture, new(flowId, startScreen), cancellationToken);

    private async Task<Result<WhatsAppApprovedChatTemplate>> FindAsync(string name, string language, FlowBinding? flow,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (settings.WabaId is not { } wabaId || !IsNumericId(wabaId)
            || settings.PhoneNumberId is not { } phoneId || !IsNumericId(phoneId)
            || string.IsNullOrWhiteSpace(settings.AccessToken) || !settings.HasWebhookSecrets
            || !IsTemplateName(name) || !IsLanguage(language))
            return WhatsAppTemplateErrors.Unavailable;

        // The provider binds templates to a WABA, not to a phone. A wrong WABA configuration must not approve a
        // matching name and language on a different account from the phone used to send the message.
        var membership = await accountProvider.VerifyPhoneAsync(wabaId, phoneId, cancellationToken);
        if (membership.IsFailure) return WhatsAppTemplateErrors.LookupUnavailable;
        if (!membership.Value) return WhatsAppTemplateErrors.Unavailable;

        try
        {
            return await ReadTemplateAsync(settings, wabaId, name, language, flow, cancellationToken);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or System.IO.IOException
            || exception is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return WhatsAppTemplateErrors.LookupUnavailable;
        }
    }

    private async Task<Result<WhatsAppApprovedChatTemplate>> ReadTemplateAsync(WhatsAppOptions settings, string wabaId, string name,
        string language, FlowBinding? flow, CancellationToken cancellationToken)
    {
        var languages = Uri.EscapeDataString(JsonSerializer.Serialize(new[] { language }));
        var route = $"{settings.GraphApiVersion}/{wabaId}/message_templates?name={Uri.EscapeDataString(name)}"
            + $"&language={languages}&fields=name,language,status,category,components&limit=25";
        string? after = null;
        var matched = false;
        WhatsAppApprovedChatTemplate? template = null;
        for (var page = 0; page < PageLimit; page++)
        {
            // Only the cursor goes in the next request. A URL supplied by the provider is never followed with this bearer.
            using var request = new HttpRequestMessage(HttpMethod.Get,
                after is null ? route : route + "&after=" + Uri.EscapeDataString(after));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.AccessToken);
            using var response = await http.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode) return WhatsAppTemplateErrors.LookupUnavailable;
            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
            var items = Value(document.RootElement, "data");
            if (items.ValueKind != JsonValueKind.Array) return WhatsAppTemplateErrors.LookupUnavailable;
            foreach (var item in items.EnumerateArray())
            {
                if (Text(item, "name") != name || Text(item, "language") != language) continue;
                if (matched) return WhatsAppTemplateErrors.Unavailable;
                matched = true;
                template = ReadApproved(item, name, language, flow);
            }
            var paging = Value(document.RootElement, "paging");
            if (Text(paging, "next") is null)
                return template is null ? WhatsAppTemplateErrors.Unavailable : template;
            after = Text(Value(paging, "cursors"), "after");
            if (after is not { Length: > 0 and <= 2048 }) return WhatsAppTemplateErrors.LookupUnavailable;
        }

        return WhatsAppTemplateErrors.LookupUnavailable;
    }

    private static WhatsAppApprovedChatTemplate? ReadApproved(JsonElement item, string name, string language, FlowBinding? flow)
    {
        if (Text(item, "status") != "APPROVED" || Text(item, "category") is not ("UTILITY" or "MARKETING")) return null;
        var components = Value(item, "components");
        if (components.ValueKind != JsonValueKind.Array || components.GetArrayLength() != 2) return null;
        var body = Text(components.EnumerateArray().FirstOrDefault(component => Text(component, "type") == "BODY"), "text");
        var buttons = Value(components.EnumerateArray().FirstOrDefault(component => Text(component, "type") == "BUTTONS"), "buttons");
        if (!IsFixedText(body, WhatsAppOutboundMessage.MaxInteractiveBodyLength)
            || buttons.ValueKind != JsonValueKind.Array || buttons.GetArrayLength() != 1)
            return null;

        var button = buttons[0];
        var title = Text(button, "text");
        if (!IsFixedText(title, WhatsAppReplyButton.MaxTitleLength) || !MatchesButton(button, flow)) return null;
        return new(name, language, body!, title!);
    }

    private static bool MatchesButton(JsonElement button, FlowBinding? flow)
    {
        if (flow is null) return Text(button, "type") == "QUICK_REPLY";
        var id = Value(button, "flow_id");
        var flowId = id.ValueKind == JsonValueKind.Number ? id.GetRawText() : Text(button, "flow_id");
        var screen = Text(button, "navigate_screen");
        return Text(button, "type") == "FLOW" && flowId == flow.Id
            && string.Equals(Text(button, "flow_action"), "NAVIGATE", StringComparison.OrdinalIgnoreCase)
            && (screen ?? "FIRST_ENTRY_SCREEN") == flow.StartScreen;
    }

    private static bool IsFixedText(string? text, int maximum) => text is { Length: > 0 } && text.Length <= maximum
        && WhatsAppOutgoingMessage.IsVisibleBody(text) && !text.Contains("{{", StringComparison.Ordinal)
        && !text.Contains("}}", StringComparison.Ordinal);

    private static bool IsTemplateName(string? value) => value is { Length: > 0 and <= 512 }
        && value.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '_');

    private static bool IsLanguage(string? value) => value is { Length: > 0 and <= 10 }
        && value.All(character => char.IsAsciiLetter(character) || character == '_');

    private static bool IsNumericId(string value) => value is { Length: > 0 and <= 64 } && value.All(char.IsAsciiDigit);

    private static JsonElement Value(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? value : default;

    private static string? Text(JsonElement item, string key) =>
        Value(item, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    private sealed record FlowBinding(string Id, string StartScreen);
}
