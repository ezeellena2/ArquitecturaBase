using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
internal static class LlmModelCatalog
{
    public const int MaxModels = 2000;

    /// <summary>The OpenAI-style list (<c>data[]</c> with <c>id</c>), as OpenAI, Anthropic, DeepSeek and compatible services answer it.</summary>
    public static Result<IReadOnlyList<AiModelResponse>> Parse(JsonElement root) => Parse(root, static (_, model) => model);

    public static Result<IReadOnlyList<AiModelResponse>> Parse(JsonElement root, Func<JsonElement, AiModelResponse, AiModelResponse> describe)
    {
        if (!root.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array || data.GetArrayLength() > MaxModels)
            return LlmErrors.ResponseInvalid;
        var models = new List<AiModelResponse>();
        foreach (var item in data.EnumerateArray())
        {
            var id = LlmHttpTransport.Text(item, "id");
            if (!AiModelIdentifier.IsValid(id)) return LlmErrors.ResponseInvalid;
            models.Add(describe(item, new(id!, Name(item, id!, "display_name", "name"))));
        }
        return Result.Success(Sort(models));
    }

    public static string Name(JsonElement item, string id, params string[] fields)
    {
        foreach (var field in fields)
            if (LlmHttpTransport.Text(item, field) is { Length: > 0 and <= 200 } name && !name.Any(char.IsControl)) return name;
        return id;
    }

    public static IReadOnlyList<AiModelResponse> Sort(IEnumerable<AiModelResponse> models) =>
        models.DistinctBy(x => x.Id, StringComparer.Ordinal).OrderBy(x => x.Id, StringComparer.Ordinal).ToArray();
}
