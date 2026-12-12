using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;

namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;

/// <summary>ADR 0046: whom a key belongs to, the provider and its normalized destination (null for a provider with a fixed one).</summary>
public sealed record AiCredentialScope(AiProvider Provider, string? Endpoint = null)
{
    public static implicit operator AiCredentialScope(AiProvider provider) => new(provider);
}
