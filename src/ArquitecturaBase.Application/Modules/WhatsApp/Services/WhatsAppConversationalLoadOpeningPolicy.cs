using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppConversationalLoadOpeningPolicy(IWhatsAppConversationRepository conversations,
    WhatsAppConversationalLoadTurnPolicy turns, WhatsAppAssistantReplyPolicy replies, TimeProvider clock)
{
    public async Task<WhatsAppConversationalLoad?> OpenAsync(WhatsAppContact contact, WhatsAppAssistantSourceRow source, CancellationToken ct)
    {
        var load = await conversations.GetActiveLoadAsync(contact.Id, ct);
        if (load is null) return null;
        if (load.ActorUserId != contact.UserId || load.LinkRevision != contact.LinkRevision)
        {
            load.EndForLink(clock.GetUtcNow().UtcDateTime);
            return null;
        }
        // A spreadsheet keeps the general turn, even when a load is paused.
        if (source.Spreadsheet is not null) return null;
        if (load.State == WhatsAppConversationalLoadState.Paused) load.Resume();
        return load.State == WhatsAppConversationalLoadState.InProgress ? load : null;
    }

    public async Task<bool> AllowAsync(WhatsAppContact contact, WhatsAppAssistantRequest row, WhatsAppConversationalLoad load,
        WhatsAppAssistantSourceRow source, CancellationToken ct)
    {
        // CC-D7: only messages interpreted by the engine count against the load's cap.
        if (!await turns.CanCreateAsync(contact.UserId!.Value, ct) || IsLoadAnswer(source) || IsLoadFile(source)
            || await turns.CountAsync(load, ct)) return true;
        await replies.HandOffLoadAsync(contact, row, WhatsAppConversationalLoadTurnPolicy.LimitCode, ct);
        return false;
    }

    public async Task<bool> AnswerOnServerAsync(WhatsAppAssistantReferenceRow reference, WhatsAppAssistantSourceRow source, CancellationToken ct) =>
        IsLoadAnswer(source) || LoadsConversation(reference) && (IsLoadFile(source) || !await turns.CanCreateAsync(reference.SubjectUserId, ct));

    internal static bool LoadsConversation(WhatsAppAssistantReferenceRow reference) =>
        reference.ContextJson is not null && WhatsAppAssistantAccessPolicy.LoadsConversation(WhatsAppAssistantSuggestionPolicy.Context(reference));

    internal static bool IsLoadFile(WhatsAppAssistantSourceRow? source) =>
        source?.Document is { ReadingJson.Length: 0 } && string.IsNullOrWhiteSpace(source.Body);

    internal static bool IsLoadAnswer(WhatsAppAssistantSourceRow? source) =>
        source?.ReplyId?.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, StringComparison.Ordinal) == true;
}
