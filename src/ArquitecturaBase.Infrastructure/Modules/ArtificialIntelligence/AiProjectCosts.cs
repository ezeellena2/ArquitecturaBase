using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Interfaces.Integrations;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using Azure;
using Azure.Core;
using Azure.Identity;
using Microsoft.Extensions.Configuration;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence;

internal sealed class AiProjectCosts(HttpClient client, IConfiguration configuration) : IAiProjectCosts
{
    private static readonly Lazy<ManagedIdentityCredential> Identity = new(() => new ManagedIdentityCredential(ManagedIdentityId.SystemAssigned));
    private static readonly AiProjectCostResponse[] Unavailable = [];

    /// <summary>
    /// AB-441: the billing service scales to zero replicas and took 21 s to answer when it woke up (measured on 2026-12-21), and then
    /// gives each provider up to 9 s. A shorter wait reported «No disponible» on every first visit after five quiet minutes.
    /// </summary>
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(45);

    public async Task<IReadOnlyList<AiProjectCostResponse>?> ReadAsync(string month, CancellationToken cancellationToken)
    {
        var endpoint = configuration["ArtificialIntelligence:Costs:Endpoint"];
        var audience = configuration["ArtificialIntelligence:Costs:Audience"];
        if (string.IsNullOrEmpty(endpoint) && string.IsNullOrEmpty(audience)) return null;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            !Guid.TryParseExact(audience, "D", out var applicationId)) return Unavailable;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Deadline);
        try
        {
            var token = await Identity.Value.GetTokenAsync(new TokenRequestContext([$"api://{applicationId}/.default"]), timeout.Token);
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(uri, "/costs/" + month));
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
            using var response = await client.SendAsync(request, timeout.Token);
            if (!response.IsSuccessStatusCode) return Unavailable;
            return await ReadReportAsync(response.Content, month, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested) { return Unavailable; }
        catch (Exception error) when (error is HttpRequestException or JsonException or AuthenticationFailedException
            or RequestFailedException or IOException or NotSupportedException) { return Unavailable; }
    }

    internal static async Task<IReadOnlyList<AiProjectCostResponse>> ReadReportAsync(
        HttpContent content, string month, CancellationToken cancellationToken)
    {
        var report = await content.ReadFromJsonAsync<Report>(cancellationToken);
        if (report is null || report.Month != month || report.CheckedAtUtc is not { Kind: DateTimeKind.Utc })
            return Unavailable;
        if (report.Reports is null)
            return report.AmountUsd.HasValue ? [new("OpenAI", report.AmountUsd, report.CheckedAtUtc)] : Unavailable;

        List<AiProjectCostResponse> costs = [];
        foreach (var item in report.Reports)
        {
            if (item?.Provider is not ("OpenAI" or "OpenRouter") || costs.Exists(cost => cost.Provider == item.Provider))
                return Unavailable;
            costs.Add(new(item.Provider, item.AmountUsd, report.CheckedAtUtc));
        }
        return costs;
    }

    private sealed record Report(string? Month, decimal? AmountUsd, DateTime? CheckedAtUtc, ProviderReport?[]? Reports);
    private sealed record ProviderReport(string? Provider, decimal? AmountUsd);
}
