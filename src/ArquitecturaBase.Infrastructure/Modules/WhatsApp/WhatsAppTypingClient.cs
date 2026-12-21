using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp;

/// <summary>AB-437: what Meta answered to «escribiendo…»: shown, or not, with its error code when it gave one.</summary>
internal sealed record WhatsAppTypingResult(bool Shown, int? MetaErrorCode = null);

/// <summary>
/// AB-437: shows «escribiendo…» on a message the person sent, with Meta's typing indicator: the dots stay until the answer arrives or
/// 25 s go by, and the same call marks the message read. Losing it only costs the dots, so it is not retried.
/// </summary>
internal interface IWhatsAppTypingClient
{
    Task<WhatsAppTypingResult> ShowAsync(string waMessageId, CancellationToken cancellationToken);
}

/// <summary>
/// The typing indicator of the Graph API («Typing indicators», confirmed on 2026-12-21): a POST to the messages of the business number
/// with the received message's wamid, answered with <c>{"success":true}</c>. Meta, the network and the timeout are a result, never an
/// exception: the caller logs it and the answer goes on. Only the cancellation of the app is propagated.
/// </summary>
internal sealed class WhatsAppTypingClient(HttpClient httpClient, IOptions<WhatsAppOptions> options) : IWhatsAppTypingClient
{
    public async Task<WhatsAppTypingResult> ShowAsync(string waMessageId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(waMessageId);

        var settings = options.Value;
        var path = $"{settings.GraphApiVersion}/{Uri.EscapeDataString(settings.PhoneNumberId ?? string.Empty)}/messages";
        var payload = new JsonObject
        {
            ["messaging_product"] = "whatsapp",
            ["status"] = "read",
            ["message_id"] = waMessageId,
            ["typing_indicator"] = new JsonObject { ["type"] = "text" },
        };

        using var request = new HttpRequestMessage(HttpMethod.Post, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.AccessToken);
        request.Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json");

        try
        {
            using var response = await httpClient.SendAsync(request, cancellationToken);
            var body = await WhatsAppCloudClient.ReadJsonAsync(response, cancellationToken);

            return response.IsSuccessStatusCode && Succeeded(body)
                ? new WhatsAppTypingResult(true)
                : new WhatsAppTypingResult(false, WhatsAppCloudClient.ErrorCodeOf(body));
        }
        catch (HttpRequestException)
        {
            return new WhatsAppTypingResult(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // The timeout of the HttpClient: the dots may not show, and that is all.
            return new WhatsAppTypingResult(false);
        }
    }

    // { "success": true }
    private static bool Succeeded(JsonElement? body) =>
        body is { ValueKind: JsonValueKind.Object } root
        && root.TryGetProperty("success", out var success)
        && success.ValueKind == JsonValueKind.True;
}
