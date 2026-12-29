using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

internal static class WhatsAppDocumentTapQuery
{
    // A continuation or a tap that kept the question's proposal, even if the notice could not go out.
    // A temporary refusal names its own request. A silent close alone is not evidence of a choice.
    internal static IQueryable<WhatsAppAssistantRequest> Applied(ApplicationDbContext db, Guid contactId) =>
        db.Set<WhatsAppAssistantRequest>().AsNoTracking().Where(reference => reference.ContactId == contactId
            && reference.Kind == WhatsAppAssistantRequestKind.Automatic
            && (reference.PreviousRequestId != null
                || (reference.State == WhatsAppAssistantRequestState.Sent || reference.State == WhatsAppAssistantRequestState.NoReply)
                && reference.ProposalId != null && reference.ProposalId != reference.RequestId));
}
