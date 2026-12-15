using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// AB-338: what a channel shows a person who follows a load conversed with the assistant. The owner of the forms names and values the
/// questions; the channel keeps the load and decides who sees the values. Without an owner, nothing is shown.
/// </summary>
public interface IStructuredConversationSource
{
    /// <summary>
    /// The load as its version reads it: the visible questions with their values and how many required ones are filled; null when
    /// the form or the version is not there.
    /// </summary>
    Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken);

    /// <summary>The responses saved by those receipts, with their number and state and no values.</summary>
    Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
        CancellationToken cancellationToken);

    /// <summary>Rule 1 and 5: whether the linked account can still create form responses.</summary>
    Task<bool> CanCreateAsync(Guid recipientUserId, CancellationToken cancellationToken);
}
