using ArquitecturaBase.Application.Models.Assistant;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>A channel can withdraw a personal read without invalidating other tools in the sealed turn.</summary>
internal interface IAssistantPersonalReadGuard
{
    Task<bool> AllowsAsync(AssistantChannelContext context, CancellationToken ct);
}
