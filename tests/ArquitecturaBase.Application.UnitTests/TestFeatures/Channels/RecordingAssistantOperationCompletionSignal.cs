using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.UnitTests.TestFeatures.Channels;

/// <summary>Anota cada aviso de cierre: el canal, el pedido y la conversación del canal (ADR 0039).</summary>
internal sealed class RecordingAssistantOperationCompletionSignal : IAssistantOperationCompletionSignal
{
    public List<string> Channels { get; } = [];
    public List<(Guid RequestId, Guid? ConversationId)> Operations { get; } = [];
    public Action? BeforeNotify { get; set; }

    public Task NotifyAsync(string channelId, Guid requestId, Guid? channelConversationId, CancellationToken cancellationToken)
    {
        BeforeNotify?.Invoke();
        Channels.Add(channelId);
        Operations.Add((requestId, channelConversationId));
        return Task.CompletedTask;
    }
}
