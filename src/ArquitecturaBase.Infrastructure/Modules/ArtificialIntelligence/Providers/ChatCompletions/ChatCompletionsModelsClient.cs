using System.Net.Http.Headers;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.ChatCompletions;

/// <summary>
/// ADR 0046: the catalog of a Chat Completions provider, <c>GET {base}/models</c> with the Bearer key, one list without pages (DeepSeek
/// documents it; Model Studio does not, and a compatible service may not have it). A missing or refused route answers the catalog as not
/// available, so the model is written by hand; DeepSeek's <c>output_modalities</c> says whether a model writes text.
/// </summary>
internal sealed class ChatCompletionsModelsClient(AiProvider provider, IHttpClientFactory factory, LlmHttpTransport transport) : ILlmProviderClient
{
    public AiProvider Provider => provider;

    public async Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
    {
        var destination = AiProviderEndpoint.Normalize(provider, request.Endpoint);
        if (destination.IsFailure) return destination.Error;
        if (AiProviderDestinations.ChatCompletionsBase(provider, destination.Value) is not { } baseUri) return AiConnectionErrors.Invalid;
        using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "models"));
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
        var client = factory.CreateClient(AiProviderDestinations.IsCustom(provider)
            ? ChatCompletionsConversationClient.CustomHttpClientName : ChatCompletionsConversationClient.FixedHttpClientName);
        var models = await transport.SendAsync(client, message, root => LlmModelCatalog.Parse(root, Describe), cancellationToken);
        if (models.IsSuccess) return new AiModelCatalog(true, models.Value);
        return provider != AiProvider.DeepSeek && models.Error == LlmErrors.ModelUnavailable ? AiModelCatalog.Unavailable : models.Error;
    }

    private static AiModelResponse Describe(JsonElement item, AiModelResponse model) =>
        item.TryGetProperty("output_modalities", out var modalities) && modalities.ValueKind == JsonValueKind.Array
            ? model with { TextGeneration = modalities.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == "text")
                ? AiModelCapability.Supported : AiModelCapability.Unsupported }
            : model;
}
