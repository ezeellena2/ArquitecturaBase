namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>Read a committed inbox decision without registering a document or preparing a send.</summary>
public interface IStructuredDocumentDecisionSource
{
    Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, CancellationToken cancellationToken);
}
