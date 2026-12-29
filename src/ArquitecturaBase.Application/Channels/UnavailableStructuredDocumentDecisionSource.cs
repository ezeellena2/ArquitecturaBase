using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableStructuredDocumentDecisionSource : IStructuredDocumentDecisionSource
{
    public Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, Guid requestId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(false);
    }

    public Task<StructuredDocumentAppliedChoice?> FindAppliedChoiceAsync(string channelId, string sourceId, Guid senderUserId, Guid documentId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<StructuredDocumentAppliedChoice?>(null);
    }
}
