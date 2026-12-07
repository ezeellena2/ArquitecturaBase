using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.Channels;

internal sealed class DisabledAssistantOperationCompletionSignal : IAssistantOperationCompletionSignal
{
    public Task NotifyAsync(string channelId, Guid requestId, Guid? channelConversationId, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
