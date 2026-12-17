namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>
/// A model the provider listed for the account. ADR 0046: what the provider says it does is kept apart from what nobody checked:
/// <see cref="AiModelCapability.Unknown"/> unless the catalog itself says so. A listed model is not proof that the account may use it.
/// </summary>
public sealed record AiModelPricingResponse(
    decimal InputUsdPerMillion,
    decimal OutputUsdPerMillion,
    decimal? CachedInputUsdPerMillion = null,
    decimal? CacheWriteUsdPerMillion = null,
    decimal? RequestUsd = null);

public sealed record AiModelResponse(string Id, string DisplayName)
{
    /// <summary>Whether the provider says it generates text (Gemini's <c>generateContent</c>).</summary>
    public AiModelCapability TextGeneration { get; init; }
    /// <summary>Whether the provider says it calls tools.</summary>
    public AiModelCapability Tools { get; init; }
    /// <summary>Canonical model slug reported by a public catalog such as OpenRouter, when distinct from <see cref="Id"/>.</summary>
    public string? CanonicalSlug { get; init; }
    /// <summary>Official tariffs reported by the catalog, when available; null when the provider does not publish them.</summary>
    public AiModelPricingResponse? Pricing { get; init; }
}

public enum AiModelCapability { Unknown, Supported, Unsupported }

/// <summary>The catalog of an account; <see cref="Available"/> is false when the provider publishes no list (Model Studio, some servers).</summary>
public sealed record AiModelCatalog(bool Available, IReadOnlyList<AiModelResponse> Models)
{
    public static AiModelCatalog Unavailable { get; } = new(false, []);
}
