using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Infrastructure.Modules.ArtificialIntelligence.Providers;

/// <summary>
/// ADR 0046: where each provider is reached. The fixed hosts come from each provider's documentation (Model Studio's are the OpenAI-compatible
/// hosts it publishes per region); a compatible service is reached at the URL the administrator saved, through
/// <see cref="PublicDestinationHandler"/>. A key goes only to the destination its connection names.
/// </summary>
internal static class AiProviderDestinations
{
    public static readonly Uri Gemini = new("https://generativelanguage.googleapis.com/");
    public static readonly Uri DeepSeek = new("https://api.deepseek.com/");

    private static readonly Dictionary<string, Uri> ModelStudio = new(StringComparer.Ordinal)
    {
        ["ap-southeast-1"] = new("https://dashscope-intl.aliyuncs.com/compatible-mode/v1/"),
        ["cn-beijing"] = new("https://dashscope.aliyuncs.com/compatible-mode/v1/"),
        ["cn-hongkong"] = new("https://cn-hongkong.dashscope.aliyuncs.com/compatible-mode/v1/"),
    };

    /// <summary>Whether the destination is one the administrator typed, which only a public-only connection may reach.</summary>
    public static bool IsCustom(AiProvider provider) => provider == AiProvider.OpenAICompatible;

    /// <summary>The base of the Chat Completions API (ending in a slash), or null when the provider or destination does not fit.</summary>
    public static Uri? ChatCompletionsBase(AiProvider provider, string? endpoint)
    {
        var normalized = AiProviderEndpoint.Normalize(provider, endpoint);
        if (normalized.IsFailure) return null;
        return provider switch
        {
            AiProvider.DeepSeek => DeepSeek,
            AiProvider.OpenRouter => new Uri("https://openrouter.ai/api/v1/"),
            AiProvider.AlibabaModelStudio => normalized.Value is { } region && ModelStudio.TryGetValue(region, out var uri) ? uri : null,
            AiProvider.OpenAICompatible => normalized.Value is { } url ? new Uri(url + "/") : null,
            _ => null,
        };
    }
}
