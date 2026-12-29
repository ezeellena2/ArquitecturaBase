using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Read a committed inbox decision without registering a document or preparing a send.</summary>
public interface IStructuredDocumentDecisionSource
{
    Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, Guid requestId, CancellationToken cancellationToken);
    Task<StructuredDocumentAppliedChoice?> FindAppliedChoiceAsync(string channelId, string sourceId, Guid senderUserId, Guid documentId,
        CancellationToken cancellationToken);
}
