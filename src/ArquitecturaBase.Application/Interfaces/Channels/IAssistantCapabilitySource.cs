using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Versioned reads and proposals. Only governed external read families offer dynamic tools.</summary>
public interface IAssistantCapabilitySource
{
    IReadOnlyList<AssistantCapabilityDefinition> Definitions { get; }
    Task<IReadOnlyList<AssistantExternalToolOffer>> ListExternalToolsAsync(AssistantCapabilityReference capability,
        AssistantChannelContext context, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<AssistantExternalToolOffer>>([]);
    Task<Result<AssistantCapabilityResponse>> ExecuteAsync(AssistantCapabilityRequest request, CancellationToken cancellationToken);
    Result<AssistantCapabilityPayload> ParseOutput(AssistantCapabilityReference capability, string outputJson);
}
