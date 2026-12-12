using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
public sealed record ListAiModelsRequest(AiProvider Provider, AiCredentialChange CredentialChange, string? ApiKey, long ExpectedRevision)
{
    /// <summary>ADR 0046: the destination the candidate or saved key goes to.</summary>
    public string? Endpoint { get; init; }

    public override string ToString() => "ListAiModelsRequest { credential: [REDACTED] }";
}
