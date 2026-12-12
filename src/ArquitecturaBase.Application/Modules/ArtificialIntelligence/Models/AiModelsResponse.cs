using ArquitecturaBase.Domain.Modules.ArtificialIntelligence;
namespace ArquitecturaBase.Application.Modules.ArtificialIntelligence.Models;
/// <summary>
/// The models of a candidate or saved key. ADR 0046: <see cref="CatalogAvailable"/> false means the provider publishes no list for it: the
/// model is written by hand, and nothing is invented.
/// </summary>
public sealed record AiModelsResponse(AiProvider Provider, long Revision, IReadOnlyList<AiModelResponse> Models)
{
    public bool CatalogAvailable { get; init; } = true;
}
