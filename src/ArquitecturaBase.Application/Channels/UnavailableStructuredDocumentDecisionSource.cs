using ArquitecturaBase.Application.Interfaces.Channels;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableStructuredDocumentDecisionSource : IStructuredDocumentDecisionSource
{
    public Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }
}
