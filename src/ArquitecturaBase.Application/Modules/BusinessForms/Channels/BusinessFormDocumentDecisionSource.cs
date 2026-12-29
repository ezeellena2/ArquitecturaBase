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
    public async Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, CancellationToken cancellationToken) =>
        await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)
        && await reader.ExistsNotSendableAsync(channelId, sourceId, senderUserId, cancellationToken);

    public async Task<StructuredDocumentAppliedChoice?> FindAppliedChoiceAsync(string channelId, string sourceId, Guid senderUserId, Guid documentId,
        CancellationToken cancellationToken)
    {
        if (!await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)) return null;
        var detail = await reader.FindProtectedChoiceAsync(channelId, sourceId, senderUserId, documentId, cancellationToken);
        return contents.ReadChoice(documentId, detail) is { } choice
            && await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken) ? choice : null;
    }
}
