using ArquitecturaBase.Application.Modules.WhatsApp.Interfaces.Persistence;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Application.Modules.WhatsApp.Services;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.Persistence;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.Persistence.Readers;

// Task 8 of the documents: the received documents. One waits within its message's retention: pending to be downloaded, after a failure
// until its next attempt (30, 90, 210, 450, 930, 1890 and 3810 seconds and then an hour more each time (H11) after the first, as a spreadsheet's), or being read by the engine while its
// content lasts, polled in every round. One that waits for its request is due only when its time passed or a text of the person (or an
// audio once transcribed) followed it; a pending one is taken before a reading, so a slow reading never holds back a reply or a handoff.
internal sealed class WhatsAppReceivedDocumentReader(ApplicationDbContext db, IWhatsAppSettingsReader settings) : IWhatsAppReceivedDocumentReader
{
    // RC3-A: the retention of Configuración › WhatsApp, read on every use (90 days until it is saved).
    private async Task<int> RetentionDaysAsync(CancellationToken ct) => (await settings.FindAsync(ct)).MessageRetentionDays;

    private IQueryable<WhatsAppMessage> Documents() => db.Set<WhatsAppMessage>().AsNoTracking().Where(message => message.Kind == WhatsAppMessageKind.ReceivedDocument
        && message.Direction == WhatsAppMessageDirection.Inbound && message.ContactId != null && message.DocumentState != null);

    private IQueryable<WhatsAppMessage> Waiting(DateTime nowUtc, int days)
    {
        var cutoff = nowUtc.AddDays(-days);
        return Documents().Where(message => message.OccurredAtUtc > cutoff && (message.DocumentState == WhatsAppDocumentState.Pending
            || message.DocumentState == WhatsAppDocumentState.Reading && (message.DocumentContentExpiresAtUtc == null || message.DocumentContentExpiresAtUtc > nowUtc)));
    }

    // One that waits for its request is due once its time passed or a text followed it (by the inbound sequence): an audio counts once
    // transcribed, as a spreadsheet waits for it.
    private IQueryable<WhatsAppMessage> Due(DateTime nowUtc, int days) => Waiting(nowUtc, days).Where(message => message.DocumentState == WhatsAppDocumentState.Reading
        || message.DocumentRequestAwaitedUntilUtc == null || message.DocumentRequestAwaitedUntilUtc <= nowUtc
                || db.Set<WhatsAppMessage>().Any(next => next.ContactId == message.ContactId && next.Direction == WhatsAppMessageDirection.Inbound
                    && next.InboundSequence > message.InboundSequence && (next.Kind == WhatsAppMessageKind.Text
                        || next.Kind == WhatsAppMessageKind.Audio && next.AudioState == WhatsAppAudioState.Completed)))
        .Where(RetryDueAt(nowUtc));

    // The audio's scale (H11: an hour more for each failure past the seventh); one being read is not waiting for a download.
    internal static Expression<Func<WhatsAppMessage, bool>> RetryDueAt(DateTime nowUtc) => message =>
        message.DocumentState == WhatsAppDocumentState.Reading || message.DocumentFirstFailureAtUtc == null || message.DocumentFirstFailureAtUtc.Value.AddSeconds(
            message.DocumentFailureCount <= 1 ? 30 : message.DocumentFailureCount == 2 ? 90 : message.DocumentFailureCount == 3 ? 210
                : message.DocumentFailureCount == 4 ? 450 : message.DocumentFailureCount == 5 ? 930 : message.DocumentFailureCount == 6 ? 1890 : message.DocumentFailureCount == 7 ? 3810 : 3810 + (message.DocumentFailureCount - 7) * 3600) <= nowUtc;

    private IQueryable<WhatsAppReceivedDocumentSourceRow> Project(IQueryable<WhatsAppMessage> documents) =>
        from message in documents
        join contact in db.Set<WhatsAppContact>().AsNoTracking() on message.ContactId equals contact.Id
        select new WhatsAppReceivedDocumentSourceRow
        {
            MessageId = message.Id, ContactId = contact.Id, OccurredAtUtc = message.OccurredAtUtc, Mode = contact.Mode, LinkedUserId = contact.UserId,
            LinkRevision = contact.LinkRevision, State = message.DocumentState!.Value, Caption = message.Body, MediaId = message.DocumentMediaId,
            ContentType = message.DocumentContentType, Sha256 = message.DocumentSha256, FileName = message.DocumentFileName,
            StorageKey = message.DocumentStorageKey, Size = message.DocumentSize, CopySha256 = message.DocumentCopySha256, Pages = message.DocumentPages,
            HasReading = message.DocumentReadingJson != null, RequestId = message.DocumentRequestId, ActorUserId = message.DocumentActorUserId,
            ContextJson = message.DocumentContextJson, CapturedLinkRevision = message.DocumentLinkRevision, ContentExpiresAtUtc = message.DocumentContentExpiresAtUtc,
            RequestAwaitedUntilUtc = message.DocumentRequestAwaitedUntilUtc,
            // AB-338, E5: a load in course, paused or being confirmed, of the account and link the chat has now.
            LoadTakes = db.Set<WhatsAppConversationalLoad>().Any(load => load.ContactId == contact.Id && load.ActorUserId == contact.UserId
                && load.LinkRevision == contact.LinkRevision && (load.State == WhatsAppConversationalLoadState.InProgress
                    || load.State == WhatsAppConversationalLoadState.Paused || load.State == WhatsAppConversationalLoadState.Confirming)),
            FollowedByText = db.Set<WhatsAppMessage>().Any(next => next.ContactId == message.ContactId && next.Direction == WhatsAppMessageDirection.Inbound
                && next.InboundSequence > message.InboundSequence && (next.Kind == WhatsAppMessageKind.Text
                    || next.Kind == WhatsAppMessageKind.Audio && next.AudioState == WhatsAppAudioState.Completed)),
            // Task 9: the business message right before it, or right after it, is a text (or an audio with its transcription) less than
            // ten minutes apart, without an assistant reply requested in between: its request, as a spreadsheet pairs. H16: the text is
            // encrypted, so only whether it is there; a blank one is stored as none.
            PairedRequest = db.Set<WhatsAppMessage>().Any(previous => previous.ContactId == message.ContactId && previous.Direction == WhatsAppMessageDirection.Inbound
                        && previous.Purpose != WhatsAppMessagePurpose.Access && previous.InboundSequence < message.InboundSequence
                        && (previous.Kind == WhatsAppMessageKind.Text || previous.Kind == WhatsAppMessageKind.Audio && previous.AudioState == WhatsAppAudioState.Completed)
                        && previous.Body != null && previous.OccurredAtUtc > message.OccurredAtUtc.AddSeconds(-PairingSeconds)
                        && !db.Set<WhatsAppMessage>().Any(between => between.ContactId == message.ContactId && between.Direction == WhatsAppMessageDirection.Inbound
                            && between.Purpose != WhatsAppMessagePurpose.Access && between.InboundSequence > previous.InboundSequence && between.InboundSequence < message.InboundSequence
                            && (between.Kind != WhatsAppMessageKind.ReceivedDocument || between.Body != null))
                        && !db.Set<WhatsAppOutgoingMessage>().Any(outgoing => outgoing.ContactId == message.ContactId && outgoing.Origin == WhatsAppMessageOrigin.Assistant
                            && outgoing.State != WhatsAppOutgoingMessageState.Failed && outgoing.RequestedAtUtc > previous.OccurredAtUtc && outgoing.RequestedAtUtc < message.OccurredAtUtc))
                || db.Set<WhatsAppMessage>().Any(next => next.ContactId == message.ContactId && next.Direction == WhatsAppMessageDirection.Inbound
                        && next.Purpose != WhatsAppMessagePurpose.Access && next.InboundSequence > message.InboundSequence
                        && (next.Kind == WhatsAppMessageKind.Text || next.Kind == WhatsAppMessageKind.Audio && next.AudioState == WhatsAppAudioState.Completed)
                        && next.Body != null && next.OccurredAtUtc < message.OccurredAtUtc.AddSeconds(PairingSeconds)
                        && !db.Set<WhatsAppMessage>().Any(between => between.ContactId == message.ContactId && between.Direction == WhatsAppMessageDirection.Inbound
                            && between.Purpose != WhatsAppMessagePurpose.Access && between.InboundSequence > message.InboundSequence && between.InboundSequence < next.InboundSequence
                            && (between.Kind != WhatsAppMessageKind.ReceivedDocument || between.Body != null))
                        && !db.Set<WhatsAppOutgoingMessage>().Any(outgoing => outgoing.ContactId == message.ContactId && outgoing.Origin == WhatsAppMessageOrigin.Assistant
                            && outgoing.State != WhatsAppOutgoingMessageState.Failed && outgoing.RequestedAtUtc > message.OccurredAtUtc && outgoing.RequestedAtUtc < next.OccurredAtUtc)),
        };

    private static readonly double PairingSeconds = WhatsAppAssistantSourcePolicy.PairingWindow.TotalSeconds;

    public async Task<IReadOnlyList<Guid>> ListPendingContactsAsync(IReadOnlyCollection<Guid> excluded, int limit, DateTime nowUtc, CancellationToken ct) =>
        await Due(nowUtc, await RetentionDaysAsync(ct)).Select(message => message.ContactId!.Value).Where(id => !excluded.Contains(id))
            .Distinct().OrderBy(id => id).Take(limit).ToListAsync(ct);

    // ADR 0039: the download of a document of the contact that waits for its attempt or for its request (until its time passed, unless a
    // text followed it, as Due says); one being read waits for the close of its reading, which wakes the contact.
    public async Task<DateTime?> FindNextAttemptAtAsync(Guid contactId, DateTime nowUtc, CancellationToken ct)
    {
        var waiting = await Waiting(nowUtc, await RetentionDaysAsync(ct))
            .Where(message => message.ContactId == contactId && message.DocumentState == WhatsAppDocumentState.Pending)
            .Select(message => new
            {
                message.DocumentFirstFailureAtUtc, message.DocumentFailureCount, message.DocumentRequestAwaitedUntilUtc,
                FollowedByText = db.Set<WhatsAppMessage>().Any(next => next.ContactId == message.ContactId && next.Direction == WhatsAppMessageDirection.Inbound
                    && next.InboundSequence > message.InboundSequence && (next.Kind == WhatsAppMessageKind.Text
                        || next.Kind == WhatsAppMessageKind.Audio && next.AudioState == WhatsAppAudioState.Completed)),
            })
            .ToListAsync(ct);
        return waiting.Count == 0 ? null : waiting.Min(row =>
        {
            var attempt = WhatsAppAcquisitionRetry.NextAttemptAtUtc(row.DocumentFirstFailureAtUtc, row.DocumentFailureCount, nowUtc);
            return row.DocumentRequestAwaitedUntilUtc is { } awaited && !row.FollowedByText && awaited > attempt ? awaited : attempt;
        });
    }

    public async Task<WhatsAppReceivedDocumentSourceRow?> FindPendingAsync(Guid contactId, DateTime nowUtc, CancellationToken ct) =>
        await Project(Due(nowUtc, await RetentionDaysAsync(ct)).Where(message => message.ContactId == contactId))
            .OrderBy(row => row.State == WhatsAppDocumentState.Reading).ThenBy(row => row.OccurredAtUtc).ThenBy(row => row.MessageId).FirstOrDefaultAsync(ct);

    public Task<WhatsAppReceivedDocumentSourceRow?> FindAsync(Guid contactId, Guid messageId, CancellationToken ct) =>
        Project(Documents().Where(message => message.ContactId == contactId && message.Id == messageId)).SingleOrDefaultAsync(ct);

    public Task<WhatsAppReceivedDocumentSourceRow?> FindByRequestAsync(Guid contactId, Guid requestId, CancellationToken ct) =>
        Project(Documents().Where(message => message.ContactId == contactId && message.DocumentRequestId == requestId)).SingleOrDefaultAsync(ct);

    // A pending document may have a copy written before its commit; any other keeps one only once it is stored.
    public async Task<IReadOnlyList<Guid>> ListRetainedMessageIdsAsync(IReadOnlyCollection<Guid> messageIds, DateTime cutoffUtc, CancellationToken ct) =>
        await Documents().Where(message => messageIds.Contains(message.Id) && message.OccurredAtUtc > cutoffUtc
                && (message.DocumentState == WhatsAppDocumentState.Pending || message.DocumentStorageKey != null))
            .Select(message => message.Id).ToListAsync(ct);
}
