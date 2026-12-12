using ArquitecturaBase.Application.Models.Notifications;
using ArquitecturaBase.Application.Modules.WhatsApp.Models;
using ArquitecturaBase.Domain.Modules.WhatsApp;
using ArquitecturaBase.Infrastructure.LiveNotices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace ArquitecturaBase.Infrastructure.Modules.WhatsApp.LiveNotices;

/// <summary>
/// Observa cambios persistidos en las entidades del chat de WhatsApp dentro de la unidad de trabajo activa y los encola en
/// <see cref="LiveNoticeOutbox"/> al completarse cada <c>SaveChanges</c> (ADR 0043). Un savepoint fallido los descarta en
/// <c>SaveChangesFailed</c>, y un rollback del caso de uso los descarta en <c>UnitOfWork</c>. Cada cambio avisa sólo a quien
/// le cambia la pantalla (A2, 2026-12-12): lo que cambia la fila de la bandeja, a todos los que leen el chat
/// (<see cref="WhatsAppLiveNotices.Chat"/>); lo leído, sólo al operador que leyó (<see cref="WhatsAppLiveNotices.ReadState"/>);
/// y el resto, que sólo se ve en la conversación abierta, al hilo (<see cref="WhatsAppLiveNotices.Thread"/>).
/// </summary>
internal sealed class WhatsAppChatLiveNoticeInterceptor(LiveNoticeOutbox liveNotices) : SaveChangesInterceptor
{
    // What WhatsAppChatReader.WithPreview reads of the newest message. A message that changes only other columns (its
    // delivery state, the request and state of an audio's transcription, a form's capture) leaves the inbox's row as it was.
    // The rule goes by column, not by kind: a transcription writes the text, so it reaches the inbox even where the preview
    // of an audio is generic, one read more instead of an inbox left behind.
    private static readonly HashSet<string> InboxPreviewProperties =
    [
        nameof(WhatsAppMessage.Body), nameof(WhatsAppMessage.Purpose), nameof(WhatsAppMessage.Origin),
        nameof(WhatsAppMessage.Kind), nameof(WhatsAppMessage.AccessEventKind), nameof(WhatsAppMessage.OccurredAtUtc),
        nameof(WhatsAppMessage.Direction), nameof(WhatsAppMessage.InboundSequence),
    ];

    private readonly HashSet<Guid> _inboxContacts = [];
    private readonly HashSet<Guid> _threadContacts = [];
    private readonly HashSet<(Guid ContactId, Guid OperatorUserId)> _reads = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Collect(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Flush(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(
        SaveChangesCompletedEventData eventData,
        int result,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(eventData);
        Flush(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        Clear();
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Clear();
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private void Collect(DbContext? context)
    {
        Clear();
        if (!liveNotices.IsInTransaction || context?.Database.CurrentTransaction is null)
        {
            return;
        }

        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            switch (entry.Entity)
            {
                case WhatsAppContact contact:
                    AddInbox(contact.Id);
                    break;
                case WhatsAppMessage message when entry.State is not EntityState.Modified
                    || entry.Properties.Any(property => property.IsModified && InboxPreviewProperties.Contains(property.Metadata.Name)):
                    AddInbox(message.ContactId);
                    break;
                case WhatsAppMessage message:
                    AddThread(message.ContactId);
                    break;
                case WhatsAppReadState readState when readState.ContactId != Guid.Empty && readState.OperatorUserId != Guid.Empty:
                    _reads.Add((readState.ContactId, readState.OperatorUserId));
                    break;
                case WhatsAppOutgoingMessage outgoing:
                    AddThread(outgoing.ContactId);
                    break;
                case WhatsAppModeChange modeChange:
                    AddThread(modeChange.ContactId);
                    break;
                case WhatsAppAssistantRequest assistantRequest:
                    AddThread(assistantRequest.ContactId);
                    break;
                case WhatsAppFlowSession flowSession:
                    AddThread(flowSession.ContactId);
                    break;
            }
        }
    }

    private void AddInbox(Guid? contactId)
    {
        if (contactId is { } id && id != Guid.Empty)
        {
            _inboxContacts.Add(id);
        }
    }

    private void AddThread(Guid? contactId)
    {
        if (contactId is { } id && id != Guid.Empty)
        {
            _threadContacts.Add(id);
        }
    }

    private void Flush(DbContext? context)
    {
        if (liveNotices.IsInTransaction && context?.Database.CurrentTransaction is not null)
        {
            // The inbox's notice also reaches the open thread and the reader: a contact gets one notice per save.
            foreach (var contactId in _inboxContacts)
            {
                liveNotices.Publish(LiveNotice.Permitted(WhatsAppLiveNotices.Chat, contactId));
            }

            foreach (var contactId in _threadContacts.Where(contactId => !_inboxContacts.Contains(contactId)))
            {
                liveNotices.Publish(LiveNotice.Permitted(WhatsAppLiveNotices.Thread, contactId));
            }

            foreach (var (contactId, operatorUserId) in _reads.Where(read => !_inboxContacts.Contains(read.ContactId)))
            {
                liveNotices.Publish(LiveNotice.ForUser(WhatsAppLiveNotices.ReadState, operatorUserId, contactId));
            }
        }

        Clear();
    }

    private void Clear()
    {
        _inboxContacts.Clear();
        _threadContacts.Clear();
        _reads.Clear();
    }
}
