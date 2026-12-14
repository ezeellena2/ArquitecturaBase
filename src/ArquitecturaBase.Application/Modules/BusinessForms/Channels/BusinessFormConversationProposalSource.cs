using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

/// <summary>AB-338, E4: the owner's side of a load's turn (<see cref="FormConversationProposalPolicy"/>). Reads only.</summary>
internal sealed class BusinessFormConversationProposalSource(FormConversationProposalPolicy proposals) : IStructuredConversationProposalSource
{
    public Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken) =>
        proposals.ProposeAsync(request, cancellationToken);
}
