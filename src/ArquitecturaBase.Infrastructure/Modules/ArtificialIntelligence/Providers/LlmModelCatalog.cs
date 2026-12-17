using System.Globalization;
using System.Text.Json;
using ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
using ArquitecturaBase.Domain.Results;
namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;
internal static class LlmModelCatalog
{
    public const int MaxModels = 2000;
    private const decimal MaxUsdPerToken = 1m;
    private const decimal MaxUsdPerRequest = 100m;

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
            var slug = LlmHttpTransport.Text(item, "canonical_slug") is { Length: > 0 and <= 200 } value && !value.Any(char.IsControl) && value != id
                ? value : null;
            var baseModel = new AiModelResponse(id!, Name(item, id!, "display_name", "name"))
            {
                CanonicalSlug = slug,
                Pricing = ParsePricing(item),
            };
            models.Add(describe(item, baseModel));
        }
        return Result.Success(Sort(models));
    }

    public static AiModelPricingResponse? ParsePricing(JsonElement item)
    {
        if (!item.TryGetProperty("pricing", out var pricing) || pricing.ValueKind != JsonValueKind.Object) return null;
        if (Rate(pricing, "prompt") is not (>= 0m and <= MaxUsdPerToken and var prompt)
            || Rate(pricing, "completion") is not (>= 0m and <= MaxUsdPerToken and var completion)) return null;
        decimal? cachedRead = Rate(pricing, "input_cache_read") is >= 0m and <= MaxUsdPerToken and var read ? read * 1_000_000m : null;
        decimal? cacheWrite = Rate(pricing, "input_cache_write") is >= 0m and <= MaxUsdPerToken and var write ? write * 1_000_000m : null;
        decimal? request = Rate(pricing, "request") is > 0m and <= MaxUsdPerRequest and var call ? call : null;
        return new AiModelPricingResponse(prompt * 1_000_000m, completion * 1_000_000m, cachedRead, cacheWrite, request);
    }

    private static decimal? Rate(JsonElement pricing, string field)
    {
        if (!pricing.TryGetProperty(field, out var element)) return null;
        if (element.ValueKind == JsonValueKind.Number && element.TryGetDecimal(out var numeric)) return numeric;
        if (element.ValueKind == JsonValueKind.String && decimal.TryParse(element.GetString(),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
            CultureInfo.InvariantCulture, out var parsed)) return parsed;
        return null;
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
