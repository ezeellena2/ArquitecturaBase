using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Channels;

/// <summary>Without an owner of forms, there is no load to show and no saved response.</summary>
internal sealed class UnavailableStructuredConversationSource : IStructuredConversationSource
{
    public Task<StructuredConversationView?> ViewAsync(StructuredConversationViewRequest request, CancellationToken cancellationToken) =>
        Task.FromResult<StructuredConversationView?>(null);

    public Task<IReadOnlyList<StructuredConversationSaved>> ListSavedAsync(IReadOnlyCollection<Guid> sourceReceiptIds, string culture,
        CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<StructuredConversationSaved>>([]);

    public Task<bool> CanCreateAsync(Guid recipientUserId, CancellationToken cancellationToken) => Task.FromResult(false);
}
