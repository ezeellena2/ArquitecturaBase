using ArquitecturaBase.Application.Common.Logging;
using ArquitecturaBase.Application.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Services;
using ArquitecturaBase.Domain.Results;
using Microsoft.Extensions.Logging;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

// Task 9 of the documents: a tap on an option of a document question gets its own reference, carrying the document, and is marked in the
// same commit, so a retry after the commit finds it answered. What it decided outside the transaction (the inbox's port and the send) is
// queued here: the chosen candidate's form, «Otro» or «la pregunta ya cambió»; a form chosen when the document was not recognized leaves a
// pending reference that continues the operation with that form fixed, which the next interpretation takes. VC1-A: so does a form chosen for a
// spreadsheet none of whose rows fit, whose continuation only loads its rows.
internal sealed class WhatsAppAssistantDocumentService(IWhatsAppAssistantReader reader,
    IWhatsAppConversationRepository conversations, IUnitOfWork unitOfWork, WhatsAppAssistantDocumentTapPolicy taps,
    WhatsAppAssistantDocumentPolicy documents, ILogger<WhatsAppAssistantDocumentService> logger) : IWhatsAppAssistantDocumentService
{
    public Task<Result> ProcessTapAsync(Guid contactId, CancellationToken ct) =>
        OperationLog.RunAsync<Result>(logger, "ProcessWhatsAppDocumentTap", async () =>
        {
            var tap = await reader.FindLatestDocumentTapAsync(contactId, ct);
            if (tap is null) return Result.Success();
            var choice = await documents.ChooseAsync(contactId, tap, ct);
            return await unitOfWork.ExecuteInTransactionAsync(async token =>
            {
                var contact = await conversations.GetForUpdateAsync(contactId, token);
                var current = await reader.FindLatestDocumentTapAsync(contactId, token);
                if (contact is null || current?.Id != tap.Id || current.ReplyId != tap.ReplyId) return Result.Success();
                return await taps.CloseAsync(contact, tap, choice, token);
            }, CommitPolicy.OnSuccess, ct);
        });
}
