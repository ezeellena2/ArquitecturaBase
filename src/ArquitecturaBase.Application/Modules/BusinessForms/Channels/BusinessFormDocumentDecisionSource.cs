using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

internal sealed class BusinessFormDocumentDecisionSource(FormReceivedDocumentAccessGuard guard, IFormReceivedDocumentReader reader,
    FormReceivedDocumentContentPolicy contents)
    : IStructuredDocumentDecisionSource
{
    public async Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, Guid requestId, CancellationToken cancellationToken)
    {
        if (!await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)) return false;
        var decisions = await reader.ListProtectedDecisionsAsync(channelId, sourceId, senderUserId, null, cancellationToken);
        return decisions.Any(row => contents.WasNotSendable(row, requestId))
            && await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken);
    }

    public async Task<StructuredDocumentAppliedChoice?> FindAppliedChoiceAsync(string channelId, string sourceId, Guid senderUserId, Guid documentId,
        CancellationToken cancellationToken)
    {
        if (!await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)) return null;
        var decisions = await reader.ListProtectedDecisionsAsync(channelId, sourceId, senderUserId, documentId, cancellationToken);
        return decisions is [var decision] && contents.ReadChoice(documentId, decision.ProtectedDetail) is { } choice
            && await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken) ? choice : null;
    }
}
