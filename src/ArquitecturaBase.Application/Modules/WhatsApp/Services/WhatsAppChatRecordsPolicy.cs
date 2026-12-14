using ArquitecturaBase.Application.Interfaces.Channels;
using ArquitecturaBase.Application.Models.StructuredData;
using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;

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

    // The thread's own reads say whether there is a load and which messages are taps on a summary: without them nothing more is read.
    public async Task<WhatsAppChatRecords> ReadThreadAsync(Guid actor, string culture, Guid contactId, IReadOnlyCollection<Guid> tapIds,
        bool hasActiveLoad, IReadOnlyCollection<Guid> receiptIds, CancellationToken cancellationToken)
    {
        var marks = tapIds.Count == 0 ? new WhatsAppChatLoadMarksRow([], []) : await loads.FindMarksAsync(contactId, tapIds, cancellationToken);
        var savedReceipts = marks.Saved.Select(tap => tap.ReceiptId).ToArray();
        var saved = (await conversations.ListSavedAsync(savedReceipts, culture, cancellationToken)).ToDictionary(item => item.SourceReceiptId);
        var read = await records.ReadAsync(actor, culture, [.. receiptIds.Union(savedReceipts)], cancellationToken);
        var load = hasActiveLoad ? await FindLoadAsync(contactId, culture, cancellationToken) : null;
        return new(read,
            marks.Paused.ToDictionary(tap => tap.MessageId, tap => new WhatsAppLoadTapResponse(tap.SummaryAtUtc)),
            marks.Saved.Where(tap => saved.ContainsKey(tap.ReceiptId))
                .ToDictionary(tap => tap.MessageId, tap => SavedReply(saved[tap.ReceiptId], read, tap.TappedAtUtc)),
            load is { } current ? new(current.Load.LoadId, current.Load.Revision, current.Load.State.ToString(), current.View.Form,
                current.View.RequiredFilled, current.View.RequiredTotal, ExpiresAt(current.Load)) : null);
    }

    /// <summary>The load in course and what its owner reads of it; null when there is no load or its form is not there.</summary>
    public async Task<(WhatsAppChatLoadRow Load, StructuredConversationView View)?> FindLoadAsync(Guid contactId, string culture,
        CancellationToken cancellationToken)
    {
        if (await loads.FindActiveAsync(contactId, clock.GetUtcNow().UtcDateTime, cancellationToken) is not { } load) return null;
        var counts = load.Files.GroupBy(file => file.FieldId).ToDictionary(group => group.Key, group => group.Count());
        var view = await conversations.ViewAsync(new(load.DefinitionId, load.VersionId, load.ActorUserId, culture, load.Values, counts),
            cancellationToken);
        return view is null ? null : (load, view);
    }

    // A receipt whose confirmation gave up does not expire.
    public static DateTime? ExpiresAt(WhatsAppChatLoadRow load) => load.Uncertain ? null : load.ExpiresAtUtc;

    public static IReadOnlyList<WhatsAppChatLoadQuestionResponse> Questions(WhatsAppChatLoadRow load, StructuredConversationView view)
    {
        var files = load.Files.ToLookup(file => file.FieldId);
        return [.. view.Values.Select(value => new WhatsAppChatLoadQuestionResponse(value.FieldId, value.Key, value.Type, value.Label,
            value.Value, value.Type is "photo" or "document"
                ? [.. files[value.FieldId].OrderBy(file => file.Position)
                    .Select(file => new WhatsAppChatLoadFileResponse(file.IsPhoto ? null : file.Name, file.ReceivedAtUtc))]
                : null))];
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
