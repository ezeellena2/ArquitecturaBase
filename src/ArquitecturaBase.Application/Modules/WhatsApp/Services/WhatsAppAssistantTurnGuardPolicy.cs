using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppAssistantTurnGuardPolicy(WhatsAppAssistantAccessPolicy access, IWhatsAppAssistantReader reader,
    IWhatsAppConversationRepository conversations, IWhatsAppAssistantRepository requests)
{
    public Task<WhatsAppContact?> LockContactAsync(Guid contactId, CancellationToken ct) =>
        conversations.GetForUpdateAsync(contactId, ct);

    public async Task<(WhatsAppContact Contact, WhatsAppAssistantRequest Request)?> LockAsync(Guid contactId, Guid requestId, CancellationToken ct)
    {
        var contact = await LockContactAsync(contactId, ct);
        var row = await requests.GetByRequestAsync(requestId, ct);
        return contact is null || row?.ContactId != contactId ? null : (contact, row);
    }

    internal static bool CanClose(WhatsAppAssistantRequest row, bool hasSelection) =>
        row.State == WhatsAppAssistantRequestState.Pending || hasSelection && row.State == WhatsAppAssistantRequestState.Ready;

    public async Task<(bool Revoked, bool LostPersonalQuery)> CheckPendingAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, CancellationToken ct)
    {
        var check = await access.RevalidateTurnAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), ct);
        return (check.Error is not null, check.LostPersonalQuery);
    }

    public async Task<bool> RevokedAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, CancellationToken ct,
        AssistantReadProposal? personalRead = null) =>
        await access.RevalidateAsync(contact, WhatsAppAssistantSuggestionPolicy.Reference(row), ct, personalRead) is not null;

    public async Task<bool> StillLatestAsync(WhatsAppAssistantRequest row, CancellationToken ct) =>
        await reader.FindLatestSourceAsync(row.ContactId, ct) is { } latest && MakesRequest(row, latest);

    internal static bool MatchesSource(WhatsAppAssistantRequest row, WhatsAppAssistantSourceRow? source) => source is not null
        && (MakesRequest(row, source) || row.SourceRecordId.HasValue && source.CapturedRecordId == row.SourceRecordId);

    // The same message, with the same attachment, still makes this request.
    internal static bool MakesRequest(WhatsAppAssistantRequest row, WhatsAppAssistantSourceRow source) =>
        MakesRequest(row.SourceMessageId, row.AttachmentMessageId, row.PreviousRequestId.HasValue, source);

    internal static bool MakesRequest(Guid sourceMessageId, Guid? attachmentMessageId, bool continues, WhatsAppAssistantSourceRow source) =>
        source.Id == sourceMessageId && WhatsAppAssistantNewMessagePolicy.CarriedAttachment(source) == attachmentMessageId
        && (source.State == WhatsAppAssistantSourceState.Ready
            || source.State == WhatsAppAssistantSourceState.Alone && (continues || source.Document is not null
                || WhatsAppAssistantSpreadsheetPolicy.Loads(source.Spreadsheet)));
}
