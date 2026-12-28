using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.Assistant;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Domain.Results;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

internal sealed class WhatsAppConversationalLoadOpeningPolicy(IWhatsAppConversationRepository conversations,
    WhatsAppConversationalLoadTurnPolicy turns, WhatsAppAssistantReplyPolicy replies, IWhatsAppAssistantReader reader,
    IEnumerable<IStructuredConversationChannel> channels, TimeProvider clock)
{
    public bool CanStart => channels.Any();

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

    // Outside the unit of work, recheck permission before decoding a tap or attaching an unread file.
    public async Task<WhatsAppAssistantServerAnswer?> PrepareServerAnswerAsync(Guid contactId, WhatsAppAssistantReferenceRow original, CancellationToken ct)
    {
        var source = await reader.FindSourceAsync(contactId, original.SourceMessageId, ct);
        var isLoad = LoadsConversation(original);
        if (isLoad && !await turns.CanCreateAsync(original.SubjectUserId, ct))
            return new(original, LoadPermissionRevoked: true);
        if (source is not null && IsLoadAnswer(source))
        {
            var answer = await turns.PrepareAnswerAsync(original, source.ReplyId, source.Body, ct);
            var replaced = answer.IsFailure && answer.Error == WhatsAppAssistantErrors.StateConflict
                ? await turns.PrepareReplacedAnswerAsync(original, source.ReplyId, ct) : null;
            return new(original, Answer: answer, ReplacedAnswer: replaced);
        }
        if (source is not null && IsLoadFile(source) && isLoad)
            return new(original, Filed: await turns.PrepareFileAsync(original, source.Document!, ct));
        return null;
    }

    public async Task<Result<WhatsAppConversationalLoadTurnPlan>?> PreparePlanAsync(Guid contactId, WhatsAppAssistantReferenceRow original,
        Result<AssistantOperationResponse> outcome, Guid? selectedDefinition, CancellationToken ct) =>
        original.State == WhatsAppAssistantRequestState.Pending && selectedDefinition is null
            && outcome.IsSuccess && WhatsAppConversationalLoadTurnPolicy.Handles(outcome.Value)
            ? await turns.PrepareAsync(original, outcome.Value, await SaidAsync(contactId, original.SourceMessageId, ct), ct,
                (await reader.FindSourceAsync(contactId, original.SourceMessageId, ct))?.Document)
            : null;

    // What the person wrote for a load's turn: the burst it read, or the message alone.
    public async Task<string?> SaidAsync(Guid contactId, Guid sourceMessageId, CancellationToken ct) =>
        await reader.FindSourceAsync(contactId, sourceMessageId, ct) is { } source
            ? await replies.BurstTextAsync(contactId, source.OccurredAtUtc, ct) ?? source.Body : null;

    internal static bool LoadsConversation(WhatsAppAssistantReferenceRow reference) =>
        reference.ContextJson is not null && WhatsAppAssistantAccessPolicy.LoadsConversation(WhatsAppAssistantSuggestionPolicy.Context(reference));

    private static bool IsLoadFile(WhatsAppAssistantSourceRow? source) =>
        source?.Document is { ReadingJson.Length: 0 } && string.IsNullOrWhiteSpace(source.Body);

    private static bool IsLoadAnswer(WhatsAppAssistantSourceRow? source) =>
        source?.ReplyId?.StartsWith(WhatsAppConversationalLoadReplyCodec.AnswerPrefix, StringComparison.Ordinal) == true;
}
