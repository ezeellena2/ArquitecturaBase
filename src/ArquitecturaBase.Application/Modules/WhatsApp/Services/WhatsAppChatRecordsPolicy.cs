using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;

namespace ArquitecturaBase.Application.Modules.WhatsApp.Services;

/// <summary>What the thread says of the loads conversed with the assistant (CC8-A), with the responses of its forms.</summary>
internal sealed record WhatsAppChatRecords(StructuredRecordReadResult Records,
    IReadOnlyDictionary<Guid, WhatsAppLoadTapResponse> PausedTaps, IReadOnlyDictionary<Guid, WhatsAppFormReplyResponse> SavedReplies,
    WhatsAppChatLoadResponse? Load);

/// <summary>
/// What the operator's chat reads of the forms' owner: the responses behind the thread's receipts and, of the loads conversed with the
/// assistant (AB-338), the one in course, the taps that were only marked and the responses they saved. It only reads; who sees the
/// values is what <see cref="IStructuredRecordSource"/> says.
/// </summary>
internal sealed class WhatsAppChatRecordsPolicy(IStructuredRecordSource records, IStructuredConversationSource conversations,
    IWhatsAppChatLoadReader loads, TimeProvider clock)
{
    public Task<StructuredRecordReadResult> ReadAsync(Guid actor, string culture, IReadOnlyCollection<Guid> receiptIds,
        CancellationToken cancellationToken) => records.ReadAsync(actor, culture, receiptIds, cancellationToken);

    // The thread's own reads say whether there is a load and what was done with each tap: without them nothing more is read.
    public async Task<WhatsAppChatRecords> ReadThreadAsync(Guid actor, string culture, Guid contactId, IReadOnlyList<WhatsAppMessageRow> messages,
        bool hasActiveLoad, IReadOnlyCollection<Guid> receiptIds, CancellationToken cancellationToken)
    {
        var confirmed = messages.Where(message => message.LoadTap is { Outcome: WhatsAppLoadTapOutcome.Saved, ReceiptId: not null }).ToArray();
        var savedReceipts = confirmed.Select(message => message.LoadTap!.ReceiptId!.Value).ToArray();
        var saved = savedReceipts.Length == 0 ? [] : (await conversations.ListSavedAsync(savedReceipts, culture, cancellationToken))
            .ToDictionary(item => item.SourceReceiptId);
        var read = await records.ReadAsync(actor, culture, [.. receiptIds.Union(savedReceipts)], cancellationToken);
        var load = hasActiveLoad ? await FindLoadAsync(contactId, culture, withValues: false, cancellationToken) : null;
        return new(read,
            messages.Where(message => message.LoadTap?.Outcome == WhatsAppLoadTapOutcome.Paused)
                .ToDictionary(message => message.Id, message => PausedTap(message.LoadTap!)),
            confirmed.Where(message => saved.ContainsKey(message.LoadTap!.ReceiptId!.Value))
                .ToDictionary(message => message.Id, message => SavedReply(saved[message.LoadTap!.ReceiptId!.Value], read, message.OccurredAtUtc)),
            load is { } current ? new(current.Load.LoadId, current.Load.Revision, current.Load.State.ToString(), current.View.Form,
                current.View.RequiredFilled, current.View.RequiredTotal, ExpiresAt(current.Load), current.Load.Uncertain) : null);
    }

    // Which button it was, by its reply id.
    private static WhatsAppLoadTapResponse PausedTap(WhatsAppChatLoadTapRow tap) =>
        new(WhatsAppConversationalLoadReplyCodec.TryParse(tap.ReplyId, out _, out _, out var action) ? action : WhatsAppConversationalLoadReplyCodec.Confirm,
            tap.SummaryAtUtc);

    /// <summary>The load in course and what its owner reads of it; null when there is no load or its form is not there.</summary>
    public async Task<(WhatsAppChatLoadRow Load, StructuredConversationView View)?> FindLoadAsync(Guid contactId, string culture,
        bool withValues, CancellationToken cancellationToken)
    {
        if (await loads.FindActiveAsync(contactId, clock.GetUtcNow().UtcDateTime, cancellationToken) is not { } load) return null;
        var counts = load.Files.GroupBy(file => file.FieldId).ToDictionary(group => group.Key, group => group.Count());
        var view = await conversations.ViewAsync(
            new(load.DefinitionId, load.VersionId, load.ActorUserId, culture, load.Values, counts, withValues)
            {
                DefaultFieldIds = load.DefaultFieldIds,
            },
            cancellationToken);
        return view is null ? null : (load, view);
    }

    // While it confirms, and once a confirmation gave up, the load does not expire.
    public static DateTime? ExpiresAt(WhatsAppChatLoadRow load) =>
        load.Uncertain || load.State == WhatsAppConversationalLoadState.Confirming ? null : load.ExpiresAtUtc;

    public static IReadOnlyList<WhatsAppChatLoadQuestionResponse> Questions(WhatsAppChatLoadRow load, StructuredConversationView view)
    {
        var files = load.Files.ToLookup(file => file.FieldId);
        return [.. view.Questions.Select(question => new WhatsAppChatLoadQuestionResponse(question.FieldId, question.Key, question.Type,
            question.Label, question.Value, question.Type is "photo" or "document"
                ? [.. files[question.FieldId].OrderBy(file => file.Position)
                    .Select(file => new WhatsAppChatLoadFileResponse(file.IsPhoto ? null : file.Name, file.ReceivedAtUtc))]
                : null,
            question.Section, question.IsDefault, load.ReviewFieldIds.Contains(question.FieldId)))];
    }

    // The number and the state are shown with whatsapp.read, like those of a form's reply; its values need formrecords.read.
    private static WhatsAppFormReplyResponse SavedReply(StructuredConversationSaved saved, StructuredRecordReadResult read, DateTime tappedAtUtc)
    {
        var record = read.CanReadRecords ? read.Replies.GetValueOrDefault(saved.SourceReceiptId) : null;
        var values = record?.Values.Select(value => new WhatsAppFormReplyValueResponse(value.FieldId, value.Key, value.Type, value.Label, value.Value)).ToArray();
        return new("Completed", saved.DefinitionId, saved.VersionId, saved.VersionNumber, record?.Name ?? saved.Name, saved.RecordId,
            saved.Number, values, ReceivedAtUtc: tappedAtUtc)
        {
            Conversational = true,
            Amendment = record?.Amendment,
            Approval = saved.State is "PendingApproval" or "Approved" or "Rejected" ? saved.State : null,
        };
    }
}
