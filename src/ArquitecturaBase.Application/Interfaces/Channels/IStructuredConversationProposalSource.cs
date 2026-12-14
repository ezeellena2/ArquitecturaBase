using ArquitecturaBase.Application.Models.StructuredData;

namespace ArquitecturaBase.Application.Interfaces.Channels;

/// <summary>
/// AB-338, E4 (rules 3 and 7): the owner of the forms reads a load conversed with the assistant and checks what the assistant proposes,
/// in the proposal mode of ADR 0037: a change is taken by its question, or left out with its code; what is not changed stays. It never
/// saves: confirming goes through <see cref="IStructuredRecordSink.CaptureConversationAsync"/>. Without an owner, nothing is read.
/// </summary>
public interface IStructuredConversationProposalSource
{
    /// <summary>The load with the changes applied; null when the form or the version is not there.</summary>
    Task<StructuredConversationProposal?> ProposeAsync(StructuredConversationProposalRequest request, CancellationToken cancellationToken);
}
