using System.Net.Http.Headers;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.ChatCompletions;

/// <summary>
/// ADR 0046: the catalog of a Chat Completions provider, <c>GET {base}/models</c> with the Bearer key except for the public OpenRouter list, one list without pages (DeepSeek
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
        var openRouter = provider == AiProvider.OpenRouter;
        if (!openRouter) message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", request.ApiKey);
        var client = factory.CreateClient(AiProviderDestinations.IsCustom(provider)
            ? ChatCompletionsConversationClient.CustomHttpClientName : ChatCompletionsConversationClient.FixedHttpClientName);
        var models = await transport.SendAsync(client, message, root => LlmModelCatalog.Parse(root, openRouter ? DescribeOpenRouter : Describe),
            cancellationToken, catalogByteLimit: openRouter ? 4 * 1024 * 1024 : null);
        if (models.IsSuccess) return new AiModelCatalog(true, models.Value);
        return provider != AiProvider.DeepSeek && models.Error == LlmErrors.ModelUnavailable ? AiModelCatalog.Unavailable : models.Error;
    }

    private static AiModelResponse DescribeOpenRouter(JsonElement item, AiModelResponse model)
    {
        if (item.TryGetProperty("architecture", out var architecture) && architecture.ValueKind == JsonValueKind.Object)
            model = Describe(architecture, model);
        if (item.TryGetProperty("supported_parameters", out var parameters) && parameters.ValueKind == JsonValueKind.Array)
            model = model with { Tools = parameters.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == "tools")
                ? AiModelCapability.Supported : AiModelCapability.Unsupported };
        return model;
    }

    private static AiModelResponse Describe(JsonElement item, AiModelResponse model) =>
        item.TryGetProperty("output_modalities", out var modalities) && modalities.ValueKind == JsonValueKind.Array
            ? model with { TextGeneration = modalities.EnumerateArray().Any(value => value.ValueKind == JsonValueKind.String && value.GetString() == "text")
                ? AiModelCapability.Supported : AiModelCapability.Unsupported }
            : model;
}
