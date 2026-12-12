using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
public sealed record LlmModelsRequest(AiProvider Provider, string ApiKey)
{
    /// <summary>The normalized region or URL, validated before; null for a provider with a fixed destination.</summary>
    public string? Endpoint { get; init; }

    public override string ToString() => "LlmModelsRequest { credential: [REDACTED] }";
}
