using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Recheck the same private publication for its authorized recipient without repeating the read.</summary>
public interface IAssistantPersonalReadSource : IAssistantCapabilitySource
{
    Task<IReadOnlyList<string>> ListSourceCodesAsync(CancellationToken cancellationToken);
    Task<bool> CanDeliverAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken);
}
