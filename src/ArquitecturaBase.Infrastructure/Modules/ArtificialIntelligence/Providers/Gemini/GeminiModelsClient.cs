using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers.Gemini;

/// <summary>
/// ADR 0046: Gemini's catalog, <c>GET v1beta/models</c> by pages of up to 1000 with <c>pageToken</c>. Whether a model generates text comes
/// from its <c>supportedGenerationMethods</c>; a listed model is still not proof that the project may call it.
/// </summary>
internal sealed class GeminiModelsClient(HttpClient client, LlmHttpTransport transport) : ILlmProviderClient
{
    public AiProvider Provider => AiProvider.Gemini;

    public async Task<Result<AiModelCatalog>> ListModelsAsync(LlmModelsRequest request, CancellationToken cancellationToken)
    {
        var models = new List<AiModelResponse>();
        var tokens = new HashSet<string>(StringComparer.Ordinal);
        string? token = null;
        for (var page = 0; page < 20; page++)
        {
            using var message = new HttpRequestMessage(HttpMethod.Get, new Uri(AiProviderDestinations.Gemini,
                "v1beta/models?pageSize=1000" + (token is null ? "" : "&pageToken=" + Uri.EscapeDataString(token))));
            message.Headers.Add("x-goog-api-key", request.ApiKey);
            var result = await transport.SendAsync(client, message, ParsePage, cancellationToken);
            if (result.IsFailure) return result.Error;
            models.AddRange(result.Value.Models);
            if (models.Count > LlmModelCatalog.MaxModels) return LlmErrors.ResponseInvalid;
            if (result.Value.Next is null) return new AiModelCatalog(true, LlmModelCatalog.Sort(models));
            token = result.Value.Next;
            if (token.Length > 512 || !tokens.Add(token)) return LlmErrors.ResponseInvalid;
        }
        return LlmErrors.ResponseInvalid;
    }

    private sealed record Page(IReadOnlyList<AiModelResponse> Models, string? Next);

    private static Result<Page> ParsePage(JsonElement root)
    {
        var models = new List<AiModelResponse>();
        if (root.TryGetProperty("models", out var items))
        {
            if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > 1000) return LlmErrors.ResponseInvalid;
            foreach (var item in items.EnumerateArray())
            {
                var name = LlmHttpTransport.Text(item, "name");
                if (name is null || !name.StartsWith("models/", StringComparison.Ordinal)) return LlmErrors.ResponseInvalid;
                var id = AiModelIdentifier.Normalize(AiProvider.Gemini, name);
                if (!AiModelIdentifier.IsValid(id)) return LlmErrors.ResponseInvalid;
                var generates = item.TryGetProperty("supportedGenerationMethods", out var methods) && methods.ValueKind == JsonValueKind.Array
                    ? methods.EnumerateArray().Any(method => method.ValueKind == JsonValueKind.String && method.GetString() == "generateContent")
                        ? AiModelCapability.Supported : AiModelCapability.Unsupported
                    : AiModelCapability.Unknown;
                models.Add(new(id, LlmModelCatalog.Name(item, id, "displayName")) { TextGeneration = generates });
            }
        }
        var next = LlmHttpTransport.Text(root, "nextPageToken");
        return new Page(models, string.IsNullOrEmpty(next) ? null : next);
    }
}
