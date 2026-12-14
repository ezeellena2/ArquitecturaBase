using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Channels;

internal sealed class UnavailableStructuredConversationProposalSource : IStructuredConversationProposalSource
{
    public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult<StructuredConversationProposal?>(null);
    }
}
