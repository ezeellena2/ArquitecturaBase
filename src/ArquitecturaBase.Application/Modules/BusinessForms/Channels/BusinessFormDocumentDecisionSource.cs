using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Modules.BusinessForms.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.BusinessForms.Services;
using ArquitecturaBase.Domain.Modules.BusinessForms;

namespace ArquitecturaBase.Application.Modules.BusinessForms.Channels;

internal sealed class BusinessFormDocumentDecisionSource(FormReceivedDocumentAccessGuard guard, IFormReceivedDocumentReader reader)
    : IStructuredDocumentDecisionSource
{
    public async Task<bool> WasNotSendableAsync(string channelId, string sourceId, Guid senderUserId, CancellationToken cancellationToken) =>
        await guard.HasAsync(senderUserId, BusinessFormsPermissions.RecordsCreate, cancellationToken)
        && await reader.ExistsNotSendableAsync(channelId, sourceId, senderUserId, cancellationToken);
}
