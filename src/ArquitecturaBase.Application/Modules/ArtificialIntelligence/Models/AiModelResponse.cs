namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>
/// A model the provider listed for the account. ADR 0046: what the provider says it does is kept apart from what nobody checked:
/// <see cref="AiModelCapability.Unknown"/> unless the catalog itself says so. A listed model is not proof that the account may use it.
/// </summary>
public sealed record AiModelResponse(string Id, string DisplayName)
{
    /// <summary>Whether the provider says it generates text (Gemini's <c>generateContent</c>).</summary>
    public AiModelCapability TextGeneration { get; init; }
    /// <summary>Whether the provider says it calls tools.</summary>
    public AiModelCapability Tools { get; init; }
}

public enum AiModelCapability { Unknown, Supported, Unsupported }

/// <summary>The catalog of an account; <see cref="Available"/> is false when the provider publishes no list (Model Studio, some servers).</summary>
public sealed record AiModelCatalog(bool Available, IReadOnlyList<AiModelResponse> Models)
{
    public static AiModelCatalog Unavailable { get; } = new(false, []);
}
