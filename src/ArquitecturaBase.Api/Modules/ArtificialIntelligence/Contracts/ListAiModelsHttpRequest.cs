using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Api.Modules.ArtificialIntelligence.Contracts;
public sealed record ListAiModelsHttpRequest(AiProvider Provider, AiCredentialChange CredentialChange, string? ApiKey, long ExpectedRevision)
{
    /// <summary>ADR 0046: the destination the key goes to, when the provider needs one.</summary>
    public string? Endpoint { get; init; }

    public override string ToString() => "ListAiModelsHttpRequest { credential: [REDACTED] }";
}
