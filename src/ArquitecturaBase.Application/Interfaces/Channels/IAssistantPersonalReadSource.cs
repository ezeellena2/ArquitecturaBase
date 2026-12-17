using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Only the selected proposal runs the read. The channel receives the bounded reply only for the authorized user.</summary>
public interface IAssistantPersonalReadSource : IAssistantCapabilitySource
{
    bool PersonalReadsEnabled { get; }
    Task<string?> RenderReadAsync(AssistantChannelContext context, AssistantReadProposal proposal, CancellationToken cancellationToken);
}
